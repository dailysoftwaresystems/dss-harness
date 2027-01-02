using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using DssHarness.Core;
using DssHarness.Core.Build;
using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Codebase.MSBuild;
using DssHarness.Core.Configuration;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Orchestration;
using DssHarness.Core.Platform;
using DssHarness.Core.Processes;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>
/// C#'s resolver binds again only what moved: a project's key is made from what its command line compiles and why a build
/// does not, each item type it makes whose name its build tool does not tell, its sources' blobs, what its generators wrote, the ids of the files outside the tree its build reads, the keys
/// of the projects it references and of the repository's projects whose output it runs as an analyzer, and the
/// repository's assemblies a load names, before anything of it is compiled - never a build file of the tree. A tree nothing moved in is bound from what
/// the graph held - its build tool asked nothing, no source read; a file that moved binds again its projects and those that
/// reference them, compiling them and what they reference alone; a build file of the tree that moved and a file of a
/// project's folder that is no source ask the build tool again of the projects whose build may read them alone, and bind
/// none of them again whose answer held - and so does a file a step of a project's build reads wherever it stands, and one
/// that comes beside it outside the project's folder; what a project's builds write, below the folders its build tool says
/// they write to, asks nothing again though the tree lists it; generated code the graph keeps out is compiled with its project and never bound; a file a project's generators read that moved runs them again, the build tool
/// asked nothing; what the resolver
/// read moving where no file of the tree moved - a project's restore and a file a step of its build reads outside the tree,
/// told by their content; the build's compiler, an analyzer
/// it runs and an assembly outside the tree it is given, each told by its module version id or, holding no .NET metadata, by
/// its content; whatever their size and write time - is said (<see cref="CodeGraphResolvers.MovedAsync"/>) and binds each project
/// that read it again, and any of them that cannot be read puts its project in doubt, naming why, until it reads; the
/// repository's assemblies a load names are part of every project's key; and the work is linear in the projects and what
/// they compile, however they share files. Its projects are SDK projects whose builds write no sources of their own
/// (<see cref="MsbuildProject.BuildWrites"/>), so every source read is one of the tree's.
/// </summary>
public sealed partial class CSharpResolverKeysTests
{
    private const string Lib = "namespace Lib;\npublic static class Thing { public static int Make() => 1; }\n";

    private const string App = "namespace App;\npublic static class Use { public static int Go() => Lib.Thing.Make(); }\n";

    private const string Other = "namespace Other;\npublic static class Alone { public static int Be() => 3; }\n";

    /// <summary>A second file of the project <see cref="Lib"/> is, calling what it declares.</summary>
    private const string Near = "namespace Lib;\npublic static class Near { public static int Go() => Thing.Make(); }\n";

    private const string Called = "namespace App;\npublic static class Use { public static int Go() => Api.Thing.Make(); }\n";

    private const string Plain = "namespace App;\npublic static class Use { public static int Go() => 2; }\n";

    /// <summary>An assembly's source of no member <see cref="Called"/> calls, of the size of <see cref="Making"/>'s: a name as long in its place.</summary>
    private const string Held = "namespace Api { public static class Thing { public static int Hold() => 1; } }\n";

    /// <summary>An assembly's source of the member <see cref="Called"/> calls.</summary>
    private const string Making = "namespace Api { public static class Thing { public static int Make() => 1; } }\n";

    /// <summary>A tree nothing moved in since it was bound is bound from what the graph held: its build tool asked nothing and none of its sources read.</summary>
    [Fact]
    public async Task ATreeNothingMovedIn_IsBoundFromWhatTheGraphHeld_AskingAndReadingNothing()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;
        tree.Files.Read.Clear();

        var second = await tree.BindAsync();

        Assert.Equal(asked, tree.Build.Started.Count);
        Assert.Empty(tree.Files.Read);
        Assert.All(first, file => Assert.Same(file.Value.Extract, second[file.Key].Extract));
        Assert.Equal(first.Select(file => (file.Key, file.Value.Tag)), second.Select(file => (file.Key, file.Value.Tag)));
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Generated code the graph keeps out (<c>generated: exclude</c>), which its project compiles, is no file its resolver is
    /// asked to bind: none is given of it, and a tree nothing moved in since is bound from what the graph held - its build
    /// tool asked nothing and none of its sources read.
    /// </summary>
    [Fact]
    public async Task AGeneratedFileTheGraphKeepsOut_IsNoFileItsResolverBinds_AndATreeNothingMovedInReadsNothing()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        tree.Generated("App/Made.g.cs", "// <auto-generated/>\nnamespace App;\npublic static class Made { public static int Go() => Use.Go(); }\n");
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;
        tree.Files.Read.Clear();

        var second = await tree.BindAsync();

        Assert.Equal(["App/App.cs"], first.Keys);
        Assert.Equal(asked, tree.Build.Started.Count);
        Assert.Empty(tree.Files.Read);
        Assert.Equal(["App/App.cs"], second.Keys);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// What a project's own code reaches - a generated file the graph keeps out, which its build compiles - is its project
    /// file's, bound by the compiler and kept beside what that file was read with: the file it is read of said with it; kept as
    /// it is while nothing it is bound from moves, its build tool asked nothing and no source read; bound again as that file
    /// moves, another project's kept; let go where the resolver failed, and bound again at the next sync; and let go as the
    /// tree's last C# file leaves.
    /// </summary>
    [Fact]
    public async Task WhatAProjectsOwnCodeReaches_IsItsProjectFiles_KeptUntilWhatItIsBoundFromMoves()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        const string made = "// <auto-generated/>\nnamespace App;\npublic static class Made { public static int Run() => Use.Go(); }\n";
        tree.Edit("App/Far.cs", "namespace App;\npublic static class Far { public static int Go() => 3; }\n");
        tree.Generated("App/Made.g.cs", made);
        await tree.BindAsync();
        var first = tree.BuiltOf("App/App.csproj")!;
        var asked = tree.Build.Started.Count;
        tree.Files.Read.Clear();

        Assert.Contains("csharp:/App/App.Use.Go()", CSharpTrees.Led(first));
        Assert.DoesNotContain("csharp:/App/App.Far.Go()", CSharpTrees.Led(first));
        Assert.Equal(["App/Made.g.cs"], first.Files);
        Assert.Empty(tree.BuiltOf("Other/Other.csproj")!.Files);

        await tree.BindAsync();

        Assert.Same(first, tree.BuiltOf("App/App.csproj"));
        Assert.Equal(asked, tree.Build.Started.Count);
        Assert.Empty(tree.Files.Read);

        tree.Generated("App/Made.g.cs", made.Replace("Use.Go", "Far.Go", StringComparison.Ordinal));
        var other = tree.BuiltOf("Other/Other.csproj");
        await tree.BindAsync(new HashSet<string>(["App/Made.g.cs"], StringComparer.Ordinal));

        Assert.Contains("csharp:/App/App.Far.Go()", CSharpTrees.Led(tree.BuiltOf("App/App.csproj")!));
        Assert.DoesNotContain("csharp:/App/App.Use.Go()", CSharpTrees.Led(tree.BuiltOf("App/App.csproj")!));
        Assert.Same(other, tree.BuiltOf("Other/Other.csproj"));

        tree.Unbound("it stopped");
        Assert.Null(tree.BuiltOf("App/App.csproj"));
        await tree.BindAsync();
        Assert.Contains("csharp:/App/App.Far.Go()", CSharpTrees.Led(tree.BuiltOf("App/App.csproj")!));

        foreach (var path in new[] { "App/App.cs", "App/Far.cs", "Other/Other.cs" })
        {
            tree.Remove(path);
        }

        await tree.BindAsync();
        Assert.Null(tree.BuiltOf("App/App.csproj"));
        Assert.Null(tree.BuiltOf("Other/Other.csproj"));
    }

    /// <summary>
    /// What the own code of a project another SDK's compiler compiles reaches is bound by that compiler, as the tree's own
    /// binds it: of the file the graph keeps out, named, and of what a run of its generators wrote, which the tree does not
    /// list; and of a project with none, nothing. Red where what a share says of its projects is dropped: the project then
    /// reaches nothing its own code reaches, and names no file.
    /// </summary>
    [Fact]
    public async Task WhatTheOwnCodeOfAProjectAnotherSdkCompilesReaches_IsBoundByItsCompiler_WhatItsGeneratorsWroteAmongIt()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Lib", Lib, packages: ["Shop.Generators"])], compilers: true);
        tree.Edit("Lib/Far.cs", "namespace Lib;\npublic static class Far { public static int Go() => 3; public static int Not() => 4; }\n");
        tree.Generated("Lib/Made.g.cs", "// <auto-generated/>\nnamespace Lib;\npublic static class Made { public static int Run() => Thing.Make(); }\n");
        tree.Build.Generator("Shop.Generators", ("Wrote.g.cs", "namespace Lib;\npublic static class Wrote { public static int Run() => Far.Go(); }\n"));
        tree.Build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");

        await tree.BindAsync();

        Assert.Equal(["csharp:/Lib/Lib.Far.Go()", "csharp:/Lib/Lib.Thing.Make()"], Members(tree.BuiltOf("Lib/Lib.csproj")!));
        Assert.Equal(["Lib/Made.g.cs"], tree.BuiltOf("Lib/Lib.csproj")!.Files);
        Assert.Null(tree.BuiltOf("Lib/Lib.csproj")!.Dynamic);
        Assert.Empty(tree.BuiltOf("App/App.csproj")!.Reaches);
        Assert.Empty(tree.BuiltOf("App/App.csproj")!.Files);
    }

    /// <summary>
    /// Of a tree that may hold agents' work, everything the C# resolver starts is inside the isolation, its answers those of a person's own
    /// tree; and the compiler of an SDK that stands where agents write is loaded into no process of the tool's: what it would bind is
    /// bound to nothing, saying so, and the other project as ever. Red where a child is started plain, or such a compiler is loaded.
    /// </summary>
    [Fact]
    public async Task ATreeOfAgentsWork_IsAskedInsideTheIsolation_AndACompilerWhereAgentsWriteIsNotLoaded()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Lib", Lib)], compilers: true);
        var agents = Path.GetDirectoryName(tree.Build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8"))!;
        var layout = new HarnessLayout(agents, agents);
        var mechanism = new PassThroughMechanism();
        using var toolchains = new HarnessFactory().GraphToolchains(CSharpTrees.Files, TestIsolation.Under(mechanism));
        var request = new CodebaseGraphSync(layout, CodebaseGraphTree.RecordLess(layout, "run"), CodebaseGraphShape.Default, "worktrees", false, "test") { AgentsWork = new GraphAgentsWork(new HarnessConfig(), layout) };
        IReadOnlyDictionary<string, CodeGraphBoundFile> bound;

        using (var held = (await toolchains.OfAsync(request.AgentsWork, request.Run, request.Tree, temp.Combine("held"), [], TestContext.Current.CancellationToken))!.Enter())
        {
            bound = await tree.BindAsync();
        }

        Assert.NotEmpty(tree.Build.Started);
        Assert.All(tree.Build.Started, started => Assert.Same(mechanism, started.Isolation?.Mechanism));
        Assert.Contains("where agents write, and what they write is not run inside this tool", Assert.Single(bound["Lib/Lib.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unbound).Why, StringComparison.Ordinal);
        Assert.DoesNotContain(bound["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unbound);
    }

    /// <summary>
    /// What a project's own code reaches is what it reaches in any of its builds: code of one file for one framework alone,
    /// and for the other alone. Red where one build's is taken in place of the other's.
    /// </summary>
    [Fact]
    public async Task WhatTheOwnCodeOfAProjectOfTwoFrameworksReaches_IsWhatItReachesInEither()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false, Frameworks = ["net9.0", "net10.0"] }.Text);
        tree.Edit("App/Far.cs", "namespace App;\npublic static class Far { public static int Go() => 3; public static int Not() => 4; }\n");
        tree.Generated("App/Made.g.cs", "// <auto-generated/>\nnamespace App;\n#if NET9_0\npublic static class Made { public static int Run() => Use.Go(); }\n#else\npublic static class Made { public static int Run() => Far.Go(); }\n#endif\n");

        await tree.BindAsync();

        Assert.Equal(["csharp:/App/App.Far.Go()", "csharp:/App/App.Use.Go()"], Members(tree.BuiltOf("App/App.csproj")!));
        Assert.Equal(["App/Made.g.cs"], tree.BuiltOf("App/App.csproj")!.Files);
    }

    /// <summary>
    /// What another language's resolver answers of its files, bound after this one's, leaves what this one keeps of the tree standing for it: the next change is judged and bound by what it touches,
    /// in the process that bound the tree and in one begun after. Red where the tree is taken for another, and every project judged again.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatAnotherLanguagesResolverAnswers_LeavesTheTreeTheOneThisOneBound(bool restarted)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        tree.Answered("tools/run.py", "python", null);
        await tree.BindAsync();
        tree.Answered("tools/run.py", "python", "pyright:1:other");

        if (restarted)
        {
            tree.Restart();
        }

        tree.Edit("App/App.cs", Plain + "// more\n");
        await tree.BindAsync(new HashSet<string> { "App/App.cs" });

        Assert.Empty(tree.Wholes);
    }

    /// <summary>
    /// A tree judged whole, what the resolver keeps standing for another, though the change it is told moved nothing of its own, has no extract of a C# file read to learn it: what binds each file, and which builds compile it, is told
    /// by its tag. Red where each is read.
    /// </summary>
    [Fact]
    public async Task ATreeJudgedWhole_NothingOfItMoved_ReadsNoExtractOfAFile()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        await tree.BindAsync();
        tree.Answered("tools/run.py", "python", null);
        tree.Extracts.Clear();

        Assert.Empty(await tree.BindAsync(new HashSet<string> { "tools/run.py" }));
        Assert.Equal("judged", Assert.Single(tree.Wholes).What);
        Assert.DoesNotContain(tree.Extracts, path => path.EndsWith(".cs", StringComparison.Ordinal));
    }

    /// <summary>
    /// A file one of a project's builds compiles no more, the other as it did, says the builds that compile it, by a change and by a bind of the whole tree alike. Red where its tag tells of its projects alone.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileOneBuildOfAProjectLetsGo_IsBoundByTheOtherAlone(bool whole)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        var project = new MsbuildProject { BuildWrites = false, Frameworks = ["net9.0", "net10.0"] }.Text;
        tree.Put("App/App.csproj", project);
        tree.Edit("App/Far.cs", "namespace App;\npublic static class Far { public static int Go() => 3; }\n");
        var bound = await tree.BindAsync();

        Assert.Equal(["App/App.csproj|net10.0", "App/App.csproj|net9.0"], bound["App/Far.cs"].Extract.Surface!.Builds);

        tree.Build.Amends(temp.Combine("App", "App.csproj"), line => line.Any(word => word.Contains("NET9_0", StringComparison.Ordinal)) ? [.. line.Where(word => !word.EndsWith("Far.cs", StringComparison.Ordinal))] : line);
        tree.Put("App/App.csproj", project + "<!-- more -->\n");
        bound = whole ? await tree.BindAsync() : await tree.BindAsync(new HashSet<string> { "App/App.csproj" });

        Assert.Equal(["App/App.csproj|net10.0"], bound["App/Far.cs"].Extract.Surface!.Builds);
    }

    /// <summary>
    /// A generated file a project compiles that the tree comes to list, its text as it was, is named as one the project's own
    /// code is read of: what it reaches is told, so it is in doubt by no name it says. Red where the project is taken for one
    /// nothing moved in.
    /// </summary>
    [Fact]
    public async Task AGeneratedFileTheTreeComesToList_IsNamedAsOneItsProjectsOwnCodeIsReadOf()
    {
        const string Made = "// <auto-generated/>\nnamespace App;\npublic static class Made { public static int Run() => Use.Go(); }\n";
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        temp.WriteFile("App/Made.g.cs", Made);
        await tree.BindAsync();

        Assert.Equal(["csharp:/App/App.Use.Go()"], Members(tree.BuiltOf("App/App.csproj")!));
        Assert.Empty(tree.BuiltOf("App/App.csproj")!.Files);

        tree.Generated("App/Made.g.cs", Made);
        await tree.BindAsync();

        Assert.Equal(["csharp:/App/App.Use.Go()"], Members(tree.BuiltOf("App/App.csproj")!));
        Assert.Equal(["App/Made.g.cs"], tree.BuiltOf("App/App.csproj")!.Files);
    }

    /// <summary>Each method of the repository's <paramref name="built"/> reaches, through what its own code declares (<see cref="CSharpTrees.Led(ExtractBuilt)"/>).</summary>
    private static IEnumerable<string> Members(ExtractBuilt built) => CSharpTrees.Led(built).Where(id => id.EndsWith(')') && !CodeGraphGeneratedMember.Is(id));

    /// <summary>
    /// What a project's own code reaches in a version of the tree is what its compiler binds it to there: generated code calling a
    /// member that a version of the project it references hides is bound to the member that hides it; a project the version
    /// moves nothing of is not answered.
    /// </summary>
    [Fact]
    public async Task AVersionOfAProjectsFile_BindsAgainWhatTheOwnCodeOfAProjectThatReferencesItReaches()
    {
        using var temp = new TempDirectory();
        const string lib = "namespace Lib;\npublic class Base\n{\n    public int Size() => 1;\n}\npublic class Child : Base\n{\n}\n";
        using var tree = new Tree(temp, [Project("Lib", lib), Project("App", Plain, references: ["Lib"]), Project("Other", Other)]);
        tree.Generated("App/Made.g.cs", "// <auto-generated/>\nnamespace App;\npublic static class Made { public static int Run(Lib.Child child) => child.Size(); }\n");
        await tree.BindAsync();

        var version = await tree.VersionWholeAsync(("Lib/Lib.cs", lib.Replace("Child : Base\n{\n", "Child : Base\n{\n    public new int Size() => 5;\n", StringComparison.Ordinal)));

        Assert.Contains("csharp:/Lib/Lib.Base.Size()", CSharpTrees.Led(tree.BuiltOf("App/App.csproj")!));
        Assert.Contains("csharp:/Lib/Lib.Child.Size()", CSharpTrees.Led(version["App/App.csproj"].Built!));
        Assert.DoesNotContain("csharp:/Lib/Lib.Base.Size()", CSharpTrees.Led(version["App/App.csproj"].Built!));
        Assert.DoesNotContain("Other/Other.csproj", version.Keys);
    }

    /// <summary>
    /// A file the graph comes to keep out - <c>generated: exclude</c> turned on, its text as it was - is no file of the
    /// repository's in its project's key any longer, so each file of its project and of each project that references it is
    /// bound again: a reference to what it declares is bound as a bind from nothing binds it, never to the node it had while
    /// the graph linked it - through what it declares, as code no file the graph links declares is, never to an outside id,
    /// for nothing the graph lacks is external: here to the id of the member it names (<see cref="CodeGraphGeneratedMember"/>); a
    /// project apart from both is kept. Red where a project's key holds its sources' content alone.
    /// </summary>
    [Fact]
    public async Task AFileTheGraphComesToKeepOut_BindsAgainEachFileThatMayNameIt_ThroughWhatItDeclares()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        tree.Edit("Lib/Near.cs", Near);
        var first = await tree.BindAsync();

        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], Targets(first["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], Targets(first["Lib/Near.cs"].Extract, "csharp:/Lib/Lib.Near.Go()", "Make"));

        tree.KeepOut("Lib/Lib.cs");
        var again = await tree.BindAsync();

        using var otherTemp = new TempDirectory();
        using var fresh = new Tree(otherTemp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        fresh.Edit("Lib/Near.cs", Near);
        fresh.KeepOut("Lib/Lib.cs");
        var made = await fresh.BindAsync();

        var id = CodeGraphGeneratedMember.Of("Lib", "M:Lib.Thing.Make");
        Assert.False(again.ContainsKey("Lib/Lib.cs"));
        Assert.Equal([id], Targets(again["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Equal(Targets(made["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"), Targets(again["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Equal([id], Targets(again["Lib/Near.cs"].Extract, "csharp:/Lib/Lib.Near.Go()", "Make"));
        Assert.Equal(Targets(made["Lib/Near.cs"].Extract, "csharp:/Lib/Lib.Near.Go()", "Make"), Targets(again["Lib/Near.cs"].Extract, "csharp:/Lib/Lib.Near.Go()", "Make"));
        Assert.Same(first["Other/Other.cs"].Extract, again["Other/Other.cs"].Extract);
    }

    /// <summary>
    /// Told the change, the C# resolver gives back none of the files it keeps as the graph holds them that the change does not
    /// name - each keeps that binding - and gives back the one the change names, its binding the very one held. Red where it
    /// gives back every file it keeps.
    /// </summary>
    [Fact]
    public async Task ToldAChange_ItGivesBackOfTheFilesItKeepsTheOnesItNamesAlone()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        var first = await tree.BindAsync();
        var told = await tree.BindAsync(new HashSet<string>(["App/App.cs"], StringComparer.Ordinal));

        Assert.Equal(["App/App.cs"], told.Keys);
        Assert.Same(first["App/App.cs"].Extract, told["App/App.cs"].Extract);
    }

    /// <summary>
    /// A project's restore run again outside the graph - its assets file written anew, no file of the tree moved, and the
    /// file's size and write time kept, its content alone new - is what the resolver read moving: that project alone is asked
    /// of its build tool again - its properties, its compiler command line - and, its answer the same, no file is bound
    /// again, its own nor those of a project that references it: the assets are read by its build tool alone, so they move
    /// its key only through the answer it gives (<see cref="CSharpProjectRecord.Outside"/>); its generators run on nothing
    /// new - their compiler does not read the assets - so its record asked again keeps what they wrote and they do not run;
    /// and then nothing moved. Red where the assets are held in its key, which binds it and App again for no change of what
    /// they compile.
    /// </summary>
    [Fact]
    public async Task AProjectsRestoreWrittenAgain_MovesWhatTheResolverRead_AndAsksItAgain_BindingNothingAgainWhereItsAnswerHeld()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        Assert.False(await tree.MovedAsync());

        var assets = temp.Combine("Lib", "obj", "project.assets.json");
        var stood = (new FileInfo(assets).Length, File.GetLastWriteTimeUtc(assets));
        File.WriteAllText(assets, File.ReadAllText(assets).Replace("\"version\": 3", "\"version\": 4", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(assets, stood.Item2);

        // Only its content tells the restore moved: its size and its write time are what they were.
        Assert.Equal(stood, (new FileInfo(assets).Length, File.GetLastWriteTimeUtc(assets)));
        Assert.True(await tree.MovedAsync());

        var again = await tree.BindAsync();
        var lib = temp.Combine("Lib", "Lib.csproj");

        Assert.Equal([("msbuild", lib), ("msbuild", lib)], Started(tree, asked));
        Assert.Same(first["Lib/Lib.cs"].Extract, again["Lib/Lib.cs"].Extract);
        Assert.Same(first["App/App.cs"].Extract, again["App/App.cs"].Extract);
        Assert.Same(first["Other/Other.cs"].Extract, again["Other/Other.cs"].Extract);
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], Targets(again["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// What telling a project's generators reads outside the tree beside its restore's assets is held in its key
    /// (<see cref="CSharpGenerators.Key"/>), so its judgement - the one owner of whether that moved - reads the project again,
    /// and its record moved tells its generators again (<see cref="CSharpGeneratorsTold.MovedSince"/>), as one moves with no file of the tree
    /// and no byte of the assets moved: a folder a package with analyzers may stand in coming, an analyzer there written, and a
    /// folder a targeting pack its restore downloaded may stand in coming; and then nothing moved.
    /// </summary>
    [Fact]
    public async Task WhatTellingAProjectsGeneratorsReadsOutsideTheTree_IsInItsKey_SoItsJudgementReadsItAgain()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        await tree.BindAsync();
        var packages = outside.Combine("packages");
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            project = new
            {
                restore = new { projectPath = temp.Combine("App", "App.csproj"), packagesPath = packages },
                frameworks = new Dictionary<string, object> { ["net10.0"] = new { downloadDependencies = new[] { new { name = "Microsoft.NETCore.App.Ref", version = "[10.0.0]" } } } },
            },
            packageFolders = new Dictionary<string, object> { [packages] = new { } },
            libraries = new Dictionary<string, object> { ["Acme/1.0.0"] = new { type = "package", path = "acme/1.0.0", files = new[] { "analyzers/dotnet/cs/Gens.dll" } } },
        }));
        await tree.BindAsync();

        Assert.False(await tree.MovedAsync());

        Directory.CreateDirectory(Path.Combine(packages, "acme", "1.0.0", "analyzers", "dotnet", "cs"));

        Assert.True(await tree.MovedAsync());

        await tree.BindAsync();
        File.WriteAllBytes(Path.Combine(packages, "acme", "1.0.0", "analyzers", "dotnet", "cs", "Gens.dll"), "no assembly"u8.ToArray());

        Assert.True(await tree.MovedAsync());

        await tree.BindAsync();
        Directory.CreateDirectory(Path.Combine(packages, "microsoft.netcore.app.ref", "10.0.0"));

        Assert.True(await tree.MovedAsync());

        await tree.BindAsync();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A targeting pack's analyzer that cannot be read as a project's key is made - held by another process - is held in the
    /// key in doubt (<see cref="CSharpGenerators.Key"/>), as a package's analyzer is: once it reads, the project's judgement
    /// reads it again, so its record moved tells its generators again (<see cref="CSharpGeneratorsTold.MovedSince"/>), never keeping the
    /// doubt it was told; and then nothing moved.
    /// </summary>
    [Fact]
    public async Task ATargetingPacksAnalyzerThatCouldNotBeRead_IsInItsProjectsKey_SoItsJudgementReadsItAgainOnceItReads()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        await tree.BindAsync();
        var packages = outside.Combine("packages");
        var analyzers = Path.Combine(packages, "microsoft.netcore.app.ref", "10.0.0", "analyzers", "dotnet", "cs");
        Directory.CreateDirectory(analyzers);
        var own = Path.Combine(analyzers, "Own.dll");
        File.Copy(typeof(Assert).Assembly.Location, own);
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            project = new
            {
                restore = new { projectPath = temp.Combine("App", "App.csproj"), packagesPath = packages },
                frameworks = new Dictionary<string, object> { ["net10.0"] = new { downloadDependencies = new[] { new { name = "Microsoft.NETCore.App.Ref", version = "[10.0.0]" } } } },
            },
            packageFolders = new Dictionary<string, object> { [packages] = new { } },
            libraries = new Dictionary<string, object>(),
        }));
        tree.Files.Unreadable.Add(own);
        await tree.BindAsync();
        tree.Files.Unreadable.Clear();

        Assert.True(await tree.MovedAsync());

        await tree.BindAsync();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A folder below a targeting pack's analyzers that cannot be listed as a project's key is made - where a real pack keeps
    /// them, <c>analyzers/dotnet/cs</c> - is held in the key in doubt and in the stamps the tree's index reads each sync
    /// (<see cref="CSharpGenerators.Key"/>), never taken for a pack of no analyzers: the telling says it; once it lists, a sync
    /// by paths of another project's file reads the project again, so the telling that follows tells it again as a whole
    /// telling does, the doubt gone.
    /// </summary>
    [Fact]
    public async Task ATargetingPacksAnalyzersFolderThatCouldNotBeListed_IsInItsProjectsKey_SoASyncByPathsReadsItAgainOnceItLists()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var packages = outside.Combine("packages");
        var analyzers = Path.Combine(packages, "microsoft.netcore.app.ref", "10.0.0", "analyzers", "dotnet", "cs");
        Directory.CreateDirectory(analyzers);
        File.Copy(typeof(Assert).Assembly.Location, Path.Combine(analyzers, "Own.dll"));
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), System.Text.Json.JsonSerializer.Serialize(new
        {
            project = new
            {
                restore = new { projectPath = temp.Combine("App", "App.csproj"), packagesPath = packages },
                frameworks = new Dictionary<string, object> { ["net10.0"] = new { downloadDependencies = new[] { new { name = "Microsoft.NETCore.App.Ref", version = "[10.0.0]" } } } },
            },
            packageFolders = new Dictionary<string, object> { [packages] = new { } },
            libraries = new Dictionary<string, object>(),
        }));
        tree.Files.Unlistable.Add(analyzers);
        await tree.BindAsync();
        var told = await tree.TellingAsync(null);
        const string Doubt = "the targeting pack 'microsoft.netcore.app.ref/10.0.0', whose analyzers could not be listed: it cannot be listed";

        Assert.Contains(Doubt, told.Given["App/App.csproj"].Generators ?? []);

        tree.Files.Unlistable.Clear();
        tree.Edit("Other/Other.cs", Other + "// moved\n");
        await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));
        var again = await tree.TellingAsync(told);

        Assert.DoesNotContain(Doubt, again.Given.GetValueOrDefault("App/App.csproj")?.Generators ?? []);
        Assert.Equal((await tree.TellingAsync(null)).Given.GetValueOrDefault("App/App.csproj")?.Generators, again.Given.GetValueOrDefault("App/App.csproj")?.Generators);
    }

    /// <summary>
    /// The restore's assets a project's key weighs are the file its build names (<c>ProjectAssetsFile</c>), wherever its build
    /// puts it: where its build puts them under an artifacts folder, an assets file written beside the project moves nothing,
    /// and its own written again moves it.
    /// </summary>
    [Fact]
    public async Task TheAssetsAProjectsKeyWeighs_AreTheFileItsBuildNames_NeverOneBesideTheProjectWhereItsBuildPutsThemElsewhere()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain) with { Artifacts = "artifacts" }]);
        await tree.BindAsync();
        var assets = temp.Combine("artifacts", "obj", "App", "project.assets.json");

        Assert.True(File.Exists(assets));
        Assert.False(File.Exists(temp.Combine("App", "obj", "project.assets.json")));
        Assert.False(await tree.MovedAsync());

        temp.WriteFile(Path.Combine("App", "obj", "project.assets.json"), "{\n  \"version\": 4\n}\n");

        Assert.False(await tree.MovedAsync());

        File.WriteAllText(assets, "{\n  \"version\": 4\n}\n");

        Assert.True(await tree.MovedAsync());
    }

    /// <summary>
    /// The telling of a project's generators keeps the record it was told by (<see cref="CSharpGeneratorsTold.MovedSince"/>), and
    /// a record the resolver writes moves its project past the tellings made before: a project its bind recorded anew - its
    /// restore's assets rewritten, no file of the tree changed - is told again by the telling that follows, by its record as it
    /// stands, as a whole telling tells it; a comparison of the tree holds what the telling it follows read
    /// (<see cref="CodeGraphGenerating.Comparing"/>).
    /// </summary>
    [Fact]
    public async Task AProjectItsBindRecordedAnew_IsToldAgain_ByTheTellingThatFollows()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        await tree.BindAsync();
        var told = await tree.TellingAsync(null);
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{\n  \"version\": 4\n}\n");
        await tree.BindAsync();

        Assert.Equal(told.Read["App/App.csproj"], (await tree.TellingAsync(told, comparing: true)).Read["App/App.csproj"]);

        var again = await tree.TellingAsync(told);

        Assert.NotEqual(told.Read["App/App.csproj"], again.Read["App/App.csproj"]);
        Assert.Equal((await tree.TellingAsync(null)).Read["App/App.csproj"], again.Read["App/App.csproj"]);
    }

    /// <summary>
    /// A sync that recorded a project anew and failed before its telling was kept leaves the telling it followed standing: the
    /// next sync's judgement finds the project's record current, and its telling - following the one kept - tells the project
    /// again all the same, as its record moved since that telling (<see cref="CSharpGeneratorsTold.MovedSince"/>), never the
    /// doubt a telling of the old record holds.
    /// </summary>
    [Fact]
    public async Task AProjectRecordedAnewBySyncThatFailedBeforeItsTellingWasKept_IsToldAgainByTheNext()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        await tree.BindAsync();
        var told = await tree.TellingAsync(null);
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{\n  \"version\": 4\n}\n");
        await tree.BindAsync();
        await tree.BindAsync();

        Assert.False(await tree.MovedAsync());

        var again = await tree.TellingAsync(told);

        Assert.NotEqual(told.Read["App/App.csproj"], again.Read["App/App.csproj"]);
        Assert.Equal((await tree.TellingAsync(null)).Read["App/App.csproj"], again.Read["App/App.csproj"]);
    }

    /// <summary>
    /// A project another process recorded anew is told again by this one's telling once its judgement reads that record: what
    /// the resolver reads of a record moves its project past the tellings made before, as what it writes does - whoever wrote it
    /// (<see cref="CSharpGeneratorsTold.MovedSince"/>).
    /// </summary>
    [Fact]
    public async Task AProjectAnotherProcessRecordedAnew_IsToldAgain_OnceThisOnesJudgementReadsItsRecord()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        await tree.BindAsync();
        var told = await tree.TellingAsync(null);
        File.WriteAllText(temp.Combine("App", "obj", "project.assets.json"), "{\n  \"version\": 4\n}\n");
        await tree.BindElsewhereAsync();
        await tree.BindAsync();

        var again = await tree.TellingAsync(told);

        Assert.NotEqual(told.Read["App/App.csproj"], again.Read["App/App.csproj"]);
        Assert.Equal((await tree.TellingAsync(null)).Read["App/App.csproj"], again.Read["App/App.csproj"]);
    }

    /// <summary>
    /// A project's record a reader found not to read - a telling of the tree's generators, as a link or a read only of the graph
    /// tells them - is said, naming it, and marked for the graph's next sync to make again (<see cref="CSharpResolver.UnreadMarks"/>):
    /// the next sync by paths asks it though its change reaches it not and this process holds its record as it was, as a whole
    /// sync asks it - its record made again as the whole sync left it, but for the restore that sync ran, which this one did
    /// not (<see cref="Unprepared"/>), and its mark taken out.
    /// </summary>
    [Fact]
    public async Task AProjectsRecordAReaderFoundNotToRead_IsMarked_AndAskedByTheNextSyncByPaths_ThoughItsChangeReachesItNot()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var place = temp.Combine("resolved");
        var record = CSharpResolver.RecordFile(place, "App/App.csproj");
        var whole = File.ReadAllText(record);
        File.WriteAllText(record, "not a record\n");

        await tree.TellingAsync(null);

        Assert.Contains($"'{record}' is {CSharpProjectRecord.What}, and does not read as one", tree.Said, StringComparison.Ordinal);
        Assert.Contains("It is taken as none, and marked for the graph's next sync to make again.", tree.Said, StringComparison.Ordinal);
        Assert.Equal(["App/App.csproj"], tree.Store.GraphResolvedUnread(CSharpResolver.UnreadMarks(place)).Values);

        tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "\n");
        await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" });

        Assert.Equal(Unprepared(whole), Unprepared(File.ReadAllText(record)));
        Assert.Empty(tree.Store.GraphResolvedUnread(CSharpResolver.UnreadMarks(place)));
    }

    /// <summary>
    /// What a marking that stopped left beside the marks - the mark's temporary, holding a project's path - is no mark: a sync
    /// by paths elsewhere asks the build tool nothing of that project, as of any its change does not reach. Red where each
    /// file among the marks is taken for one, so the project is asked again at every sync.
    /// </summary>
    [Fact]
    public async Task WhatAStoppedMarkingLeft_AsksNothingOfItsProject_AtASyncByPathsElsewhere()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var marks = CSharpResolver.UnreadMarks(temp.Combine("resolved"));
        Directory.CreateDirectory(marks);
        File.WriteAllText(TemporaryBeside.For(Path.Combine(marks, CSharpResolver.RecordName("App/App.csproj"))), "App/App.csproj");
        tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "\n");
        var asked = tree.Build.Started.Count;

        await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" });

        Assert.Empty(Asked(tree, asked));
    }

    /// <summary>
    /// The mark of a project's record that reads again - made again by another process that could not take the mark out - is
    /// taken out by the next sync, by paths or whole, of a process that never saw it marked: listed as the sync judges the
    /// tree, the project asked as marked where the sync is by paths, and its record made again as it was, but for the restore
    /// the first sync ran (<see cref="Unprepared"/>).
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task TheMarkOfARecordThatReadsAgain_IsTakenOutByTheNextSync_ByPathsOrWhole(bool byPaths)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var place = temp.Combine("resolved");
        var record = CSharpResolver.RecordFile(place, "App/App.csproj");
        var whole = File.ReadAllText(record);
        File.WriteAllText(record, "not a record\n");
        await tree.TellingAsync(null);
        File.WriteAllText(record, whole);
        tree.Restart();
        tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "\n");

        await (byPaths ? tree.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" }) : tree.BindAsync());

        Assert.Empty(tree.Store.GraphResolvedUnread(CSharpResolver.UnreadMarks(place)));
        Assert.Equal(Unprepared(whole), Unprepared(File.ReadAllText(record)));
    }

    /// <summary>
    /// A project the tree no longer lists, whose record a reader found not to read and marked, has its mark taken out with its
    /// record by the whole sync that forgets it, and what the resolver saw of it with them: the marks a sync by paths lists, and
    /// what the resolver holds of the place, grow with the tree, never its history - the later sync by paths takes as many
    /// steps as one of a tree that never held the project. Red where the mark of a project gone stays, listed at every sync.
    /// </summary>
    [Fact]
    public async Task AProjectGoneWhileItsRecordIsMarked_TakesItsMarkWithIt_AndTheNextSyncByPathsTakesNoStepForIt()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        using var plainTemp = new TempDirectory();
        using var plain = new Tree(plainTemp, [Project("Other", Other)]);
        await tree.BindAsync();
        await plain.BindAsync();
        var place = temp.Combine("resolved");
        File.WriteAllText(CSharpResolver.RecordFile(place, "App/App.csproj"), "not a record\n");
        await tree.TellingAsync(null);

        // The premise: the project's record is marked, and the resolver saw it so.
        Assert.Equal(["App/App.csproj"], tree.Store.GraphResolvedUnread(CSharpResolver.UnreadMarks(place)).Values);
        Assert.Equal([place], tree.Resolver.Places.Select(each => each.Place));
        Assert.Equal(["App/App.csproj", "Other/Other.csproj"], tree.Resolver.Places.Single().Projects);

        tree.Remove("App/App.csproj");
        tree.Remove("App/App.cs");
        await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "App/App.csproj", "App/App.cs" });

        Assert.Empty(tree.Store.GraphResolvedUnread(CSharpResolver.UnreadMarks(place)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(CSharpResolver.UnreadMarks(place)));
        Assert.Equal(["Other/Other.csproj"], tree.Resolver.Places.Single().Projects);

        tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "\n");
        plain.Edit("Other/Other.cs", plain.Text("Other/Other.cs") + "\n");
        var steps = await Work.CountedAsync(() => tree.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" }));
        var plainSteps = await Work.CountedAsync(() => plain.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" }));

        Assert.Equal(plainSteps, steps);
    }

    /// <summary>
    /// A project's record found not to read is marked by one name, as its record is named - its path as the index names it,
    /// case included, held inside the mark - one file directly below the marks, taken out whole: a project whose folder was
    /// renamed in case alone, its old record marked, then its new one marked, is asked by the next sync by paths and its
    /// record made again (<see cref="Unprepared"/>), whichever way the file system folds case, and no mark or folder of a mark is left. Red where a mark
    /// is named by the project's path as folders the file system spells as it first made them.
    /// </summary>
    [Fact]
    public async Task AProjectRenamedInCaseAlone_IsAskedByItsMark_AndNoMarkOrFolderOfOneIsLeft()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain) with { Folder = "app" }, Project("Other", Other)]);
        await tree.BindAsync();
        var place = temp.Combine("resolved");
        var marks = CSharpResolver.UnreadMarks(place);
        File.WriteAllText(CSharpResolver.RecordFile(place, "app/App.csproj"), "not a record\n");
        await tree.TellingAsync(null);

        // The premise: one file directly below the marks, named as the record is, holding the project's path.
        Assert.Equal([Path.Combine(marks, CSharpResolver.RecordName("app/App.csproj"))], Directory.EnumerateFileSystemEntries(marks));
        Assert.Equal("app/App.csproj", File.ReadAllText(Path.Combine(marks, CSharpResolver.RecordName("app/App.csproj"))));

        tree.Remove("app/App.csproj");
        tree.Remove("app/App.cs");
        tree.Add(Project("App", Plain));
        await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "app/App.csproj", "app/App.cs", "App/App.csproj", "App/App.cs" });
        var record = CSharpResolver.RecordFile(place, "App/App.csproj");
        var whole = File.ReadAllText(record);
        File.WriteAllText(record, "not a record\n");
        await tree.TellingAsync(null);

        Assert.Equal(["App/App.csproj"], tree.Store.GraphResolvedUnread(marks).Values);

        tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "\n");
        await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" });

        Assert.Equal(Unprepared(whole), Unprepared(File.ReadAllText(record)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(marks));
    }

    /// <summary>
    /// A place the service dropped - a view taken out - is forgotten by the resolver whole: what its last bind left there and
    /// what it saw of the place's records, so what the resolver holds grows with the trees the graph holds, never with the
    /// history of those it held. Red where the resolver keeps either.
    /// </summary>
    [Fact]
    public async Task APlaceDropped_IsForgottenByTheResolver_ItsBindAndWhatItSawThereAlike()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        await tree.BindAsync(tree.Preparation(), place: "elsewhere");
        var place = temp.Combine("resolved");
        var elsewhere = temp.Combine("elsewhere");

        // The premise: the resolver holds both places, a bind's state and the records it saw.
        Assert.Equal([elsewhere, place], tree.Resolver.Places.Select(each => each.Place));
        Assert.All(tree.Resolver.Places, each => Assert.Equal(["App/App.csproj", "Other/Other.csproj"], each.Projects));

        tree.Resolver.Dropped(place);

        Assert.Equal([elsewhere], tree.Resolver.Places.Select(each => each.Place));
    }

    /// <summary>
    /// A tree none of whose C# files the resolver binds has its records read again by no judgement, so none is seen to move:
    /// each of its projects whose telling read outside the tree is told again at each telling, as though its record moved -
    /// its restore's assets read as they stand, one rewritten since the telling it follows told by what it holds now - and
    /// none of it is a whole fallback to say. Red where that project is told by the change alone.
    /// </summary>
    [Fact]
    public async Task ATreeNoneOfWhoseFilesTheResolverBinds_TellsAgainEachProjectWhoseTellingReadOutsideIt()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain, packages: ["Shop.Generators"]) with { Artifacts = "artifacts" }]);
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace App;\npublic static class Made { }\n"));
        await tree.BindAsync();
        var assets = temp.Combine("artifacts", "obj", "App", "project.assets.json");
        File.WriteAllText(assets, Restore("First"));
        tree.Remove("App/App.cs");
        await tree.BindAsync();
        var told = await tree.TellingAsync(null);
        File.WriteAllText(assets, Restore("Second"));
        await tree.BindAsync();

        var again = await tree.TellingAsync(told);

        Assert.Contains("the package 'First/1.0.0', whose analyzers are not where its restore puts them", told.Given["App/App.csproj"].Generators!);
        Assert.Contains("the package 'Second/1.0.0', whose analyzers are not where its restore puts them", again.Given["App/App.csproj"].Generators!);

        // The assets of a restore of the project holding only the package of the id package, with analyzers, outside the tree.
        string Restore(string package) => System.Text.Json.JsonSerializer.Serialize(new
        {
            project = new { restore = new { projectPath = temp.Combine("App", "App.csproj"), packagesPath = outside.Combine("packages") } },
            libraries = new Dictionary<string, object> { [$"{package}/1.0.0"] = new { type = "package", path = $"{package.ToLowerInvariant()}/1.0.0", files = new[] { "analyzers/dotnet/cs/Gens.dll" } } },
        });
    }

    /// <summary>
    /// A tree with no C# file nor project at all - another language's - is told no generators, the resolver asked nothing of it,
    /// by what its change holds and what its maker keeps of it: in trees of 10, 20 and 30 files, the telling a change of one
    /// file follows takes as many steps. Red where every file of such a tree is looked at to say it holds none.
    /// </summary>
    [Fact]
    public async Task ATreeWithNoCSharpFile_IsToldNoGenerators_InAsManyStepsWhateverItsSize()
    {
        var measured = new List<long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            using var temp = new TempDirectory();
            using var tree = new Tree(temp, []);
            var files = Enumerable.Range(0, size).Select(at => $"docs/n{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}.md").ToDictionary(path => path, path =>
            {
                var reader = CodeGraphExtractors.OfThisBuild.ClaimantsOf(path)[0].Extractor;
                tree.Put(path, "# Note\n");
                return new CodeGraphFile(path, reader.Language, reader.Extract(new CodeFileInput(path, "# Note\n")));
            }, StringComparer.Ordinal);
            var told = await tree.TellingAsync(null, files, []);

            Assert.Same(CodeGraphGenerated.NotAsked, told);

            measured.Add(await Work.CountedAsync(async () => Assert.Same(CodeGraphGenerated.NotAsked, await tree.TellingAsync(told, files, ["docs/n000.md"]))));
        }

        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>
    /// The telling that follows a bind that recorded one project anew tells that project again, by its record as it stands,
    /// and every other by the telling it follows: in trees of 2, 3 and 4 projects it takes as many steps - the records seen to
    /// move since that telling found from the latest back to it, a step each that moved. Red on
    /// its count where the telling tells every project again, or the records seen are walked whole to find what moved.
    /// </summary>
    [Fact]
    public async Task ATellingAfterOneProjectWasRecordedAnew_TellsItAgain_InAsManyStepsWhateverTheTreeHolds()
    {
        var measured = new List<long>();
        var still = new List<long>();

        foreach (var size in new[] { 2, 3, 4 })
        {
            using var temp = new TempDirectory();
            using var tree = new Tree(temp, [.. Enumerable.Range(0, size).Select(at => Project($"P{at}", Plain))]);
            await tree.BindAsync();
            var files = tree.ProjectFiles();
            var told = Assert.IsType<CSharpGeneratorsTold>(await tree.TellingAsync(null, files, []));

            // Every project's telling reads outside the tree, and each is keyed by its record: none told again at each telling.
            Assert.All(Enumerable.Range(0, size), at => Assert.Contains($"P{at}/P{at}.csproj", told.Read.Keys));
            Assert.Empty(told.Unkeyed);
            File.WriteAllText(temp.Combine("P0", "obj", "project.assets.json"), "{\n  \"version\": 4\n}\n");
            await tree.BindAsync();
            CodeGraphGenerated? again = null;

            measured.Add(await Work.CountedAsync(async () => again = await tree.TellingAsync(told, files, [])));

            var telling = Assert.IsType<CSharpGeneratorsTold>(again);
            Assert.NotEqual(told.Read["P0/P0.csproj"], telling.Read["P0/P0.csproj"]);
            Assert.Equal((await tree.TellingAsync(null)).Read["P0/P0.csproj"], telling.Read["P0/P0.csproj"]);
            Assert.All(Enumerable.Range(1, size - 1), at => Assert.Equal(told.Read[$"P{at}/P{at}.csproj"], telling.Read[$"P{at}/P{at}.csproj"]));

            // The telling's own steps are the moved project's alone (CSharpGenerators.Of): one that follows it with nothing
            // moved since takes as many steps whatever the tree holds, a step no project.
            still.Add(await Work.CountedAsync(async () => _ = await tree.TellingAsync(telling, files, [])));
        }

        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
        Assert.True(measured[0] > still[0]);
        Assert.Equal(still[0], still[1]);
        Assert.Equal(still[0], still[2]);
    }

    /// <summary>
    /// The restore whose packages a project is told the generators of (<see cref="ICodeGraphResolver.GeneratingAsync"/>) is the one
    /// its build names (<c>ProjectAssetsFile</c>), as the record of its bind keeps it: where its build puts its assets under an
    /// artifacts folder, the packages those hold are told, never those of assets written beside the project for it.
    /// </summary>
    [Fact]
    public async Task TheGeneratorsAProjectIsTold_AreOfTheRestoreItsBuildNames_NeverOfOneBesideTheProject()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain, packages: ["Shop.Generators"]) with { Artifacts = "artifacts" }]);
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace App;\npublic static class Made { }\n"));
        await tree.BindAsync();
        File.WriteAllText(temp.Combine("artifacts", "obj", "App", "project.assets.json"), Restore("Named"));
        temp.WriteFile(Path.Combine("App", "obj", "project.assets.json"), Restore("Beside"));

        Assert.Equal(
            ["the package 'Named/1.0.0', whose analyzers are not where its restore puts them", "the package 'Shop.Generators', which its restore does not hold"],
            (await tree.GeneratingAsync())["App/App.csproj"].Generators!.Where(said => said.StartsWith("the package '", StringComparison.Ordinal)));

        // The assets of a restore of the project holding only the package of the id package, with analyzers, outside the tree.
        string Restore(string package) => System.Text.Json.JsonSerializer.Serialize(new
        {
            project = new { restore = new { projectPath = temp.Combine("App", "App.csproj"), packagesPath = outside.Combine("packages") } },
            libraries = new Dictionary<string, object> { [$"{package}/1.0.0"] = new { type = "package", path = $"{package.ToLowerInvariant()}/1.0.0", files = new[] { "analyzers/dotnet/cs/Gens.dll" } } },
        });
    }

    /// <summary>
    /// An assembly a project is given by its path that no project of the tree builds, outside the tree, rewritten in place -
    /// no file of the tree moved, and the assembly's size and write time kept, its module version id alone new - is what the
    /// resolver read moving: that project alone is asked of its build tool again and its files bound against the assembly as
    /// it stands now, the call it gave no member of - in error, a doubt - bound to the member it holds since, outside the
    /// repository; no other project's files bound again; and then nothing moved.
    /// </summary>
    [Fact]
    public async Task AnAssemblyOutsideTheTreeRewrittenInPlace_MovesWhatTheResolverRead_AndBindsItsProjectAgainstIt()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", Held));
        using var tree = new Tree(temp, [Project("App", Called, assemblies: [api]), Project("Other", Other)]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        Assert.Equal([(2, CodeGraphResolverMarks.InError)], first["App/App.cs"].Extract.Dynamic.Select(mark => (mark.Line, mark.Kind)));
        Assert.StartsWith("the compiler cannot bind 'Make': CS0117: ", first["App/App.cs"].Extract.Dynamic[0].Why, StringComparison.Ordinal);
        Assert.Equal([], Targets(first["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.False(await tree.MovedAsync());

        var stood = (new FileInfo(api).Length, File.GetLastWriteTimeUtc(api));
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", Making));
        File.SetLastWriteTimeUtc(api, stood.Item2);

        // Only its id tells the assembly moved: its size and its write time are what they were.
        Assert.Equal(stood, (new FileInfo(api).Length, File.GetLastWriteTimeUtc(api)));
        Assert.True(await tree.MovedAsync());

        var again = await tree.BindAsync();
        var app = temp.Combine("App", "App.csproj");

        Assert.Equal([("msbuild", app), ("msbuild", app), ("exec", temp.Combine("App"))], Started(tree, asked));
        Assert.Empty(again["App/App.cs"].Extract.Dynamic);
        Assert.Equal([CodeGraphOutside.Of("Api", "M:Api.Thing.Make")], Targets(again["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Same(first["Other/Other.cs"].Extract, again["Other/Other.cs"].Extract);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// An assembly the build runs outside the tree - its own compiler, an analyzer whose generators write sources of the
    /// project - rewritten in place, no file of the tree moved, and its size and write time kept, its module version id alone
    /// new, is what the resolver read moving: each project whose build runs it is asked of its build tool again - every project
    /// asked before any generator runs - its generators run again, by what runs them that moved however the records asked
    /// again keep what they wrote, and its files bound again; and then nothing moved.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAssemblyTheBuildRunsRewrittenInPlace_MovesWhatTheResolverRead_AndBindsAgainEachProjectThatRunsIt(bool compiler)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Compiles();
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        Assert.False(await tree.MovedAsync());

        var run = compiler ? tree.Build.Compiler : tree.Build.RegexGenerator;
        var stood = (new FileInfo(run).Length, File.GetLastWriteTimeUtc(run));
        File.WriteAllBytes(run, CSharpAssemblyIdsTests.WithModuleVersionId(File.ReadAllBytes(run), CSharpAssemblyIdsTests.Renewed));
        File.SetLastWriteTimeUtc(run, stood.Item2);

        // Only its id tells the assembly moved: its size and its write time are what they were.
        Assert.Equal(stood, (new FileInfo(run).Length, File.GetLastWriteTimeUtc(run)));
        Assert.True(await tree.MovedAsync());

        var again = await tree.BindAsync();
        var app = temp.Combine("App", "App.csproj");
        var other = temp.Combine("Other", "Other.csproj");

        // Each project's readiness asked before the bind, as a sync prepares every project it reads again, then each asked.
        Assert.Equal([("msbuild", app), ("msbuild", other), ("msbuild", app), ("msbuild", other), ("exec", temp.Combine("App")), ("exec", temp.Combine("Other"))], Started(tree, asked));
        Assert.NotSame(first["App/App.cs"].Extract, again["App/App.cs"].Extract);
        Assert.NotSame(first["Other/Other.cs"].Extract, again["Other/Other.cs"].Extract);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A file a project is given as an assembly that holds no .NET metadata - a native image, bytes of no image - has no
    /// module version id to tell it by, so it is told by its content: rewritten in place keeping its size and its write time,
    /// it is what the resolver read moving - that project alone asked of its build tool again and its files bound again, no
    /// other project's - and then nothing moved.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AReferenceOfNoDotnetMetadataRewrittenInPlace_MovesWhatTheResolverRead_ByItsContent(bool native)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var given = outside.Combine("Native.dll");
        File.WriteAllBytes(given, native ? CSharpAssemblyIdsTests.Native(1) : CSharpAssemblyIdsTests.NoImage('a'));
        using var tree = new Tree(temp, [Project("App", Plain, assemblies: [given]), Project("Other", Other)]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        Assert.False(await tree.MovedAsync());

        var stood = (new FileInfo(given).Length, File.GetLastWriteTimeUtc(given));
        File.WriteAllBytes(given, native ? CSharpAssemblyIdsTests.Native(2) : CSharpAssemblyIdsTests.NoImage('b'));
        File.SetLastWriteTimeUtc(given, stood.Item2);

        // Only its content tells the file moved: its size and its write time are what they were.
        Assert.Equal(stood, (new FileInfo(given).Length, File.GetLastWriteTimeUtc(given)));
        Assert.True(await tree.MovedAsync());

        var again = await tree.BindAsync();
        var app = temp.Combine("App", "App.csproj");

        Assert.Equal([("msbuild", app), ("msbuild", app), ("exec", temp.Combine("App"))], Started(tree, asked));
        Assert.NotSame(first["App/App.cs"].Extract, again["App/App.cs"].Extract);
        Assert.Same(first["Other/Other.cs"].Extract, again["Other/Other.cs"].Extract);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// An assembly a project is given that is there and cannot be read is no state to bind the project's files against: the
    /// project is asked of its build tool again and said not compiled, its file's doubt naming the assembly and why - no other
    /// project asked, nor its files bound again, as nothing they name is of it; the failure is never kept as its answer, so what the resolver read still
    /// moved; and once the assembly reads, the project is asked again - its item types listed again, as the record that said
    /// it not compiled names no build to keep them of - and its files bound against it, and then nothing moved.
    /// </summary>
    [Fact]
    public async Task AnAssemblyThatCannotBeRead_PutsItsProjectInDoubtNamingWhy_UntilItReads()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", Making));
        using var tree = new Tree(temp, [Project("App", Called, assemblies: [api]), Project("Other", Other)]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;
        var app = temp.Combine("App", "App.csproj");

        Assert.Equal([CodeGraphOutside.Of("Api", "M:Api.Thing.Make")], Targets(first["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.False(await tree.MovedAsync());

        tree.Files.Unreadable.Add(api);

        Assert.True(await tree.MovedAsync());

        var held = await tree.BindAsync();

        Assert.Equal([("msbuild", app), ("msbuild", app)], Started(tree, asked));
        Assert.Equal(
            new ExtractDynamic(1, $"its project 'App/App.csproj' is not compiled: its reference '{api}' cannot be read: it is held by another process", CodeGraphResolverMarks.Unbound),
            held["App/App.cs"].Extract.Dynamic[0]);
        Assert.Same(first["Other/Other.cs"].Extract, held["Other/Other.cs"].Extract);
        Assert.True(await tree.MovedAsync());

        tree.Files.Unreadable.Clear();
        asked = tree.Build.Started.Count;
        var again = await tree.BindAsync();

        // The record the held bind made names no build, so no listing of it is kept: its item types are listed again.
        Assert.Equal([("msbuild", app), ("msbuild", app), ("msbuild", app), ("msbuild", app), ("exec", temp.Combine("App"))], Started(tree, asked));
        Assert.Empty(again["App/App.cs"].Extract.Dynamic);
        Assert.Equal([CodeGraphOutside.Of("Api", "M:Api.Thing.Make")], Targets(again["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Same(held["Other/Other.cs"].Extract, again["Other/Other.cs"].Extract);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A file outside the tree the build reads besides the assemblies it is given - its restore's assets, its own compiler,
    /// an analyzer it runs, a file a step of it reads, the key file it is signed with - that is there and cannot be read is, like any of them, no state to bind the project's files
    /// against, never passed over: the project is asked of its build tool again and said not compiled, its file's doubt naming
    /// the file and why; what the resolver read still moved; and once the file reads, the project is asked again - its item
    /// types listed again, as the record that said it not compiled names no build to keep them of - and its files bound, and
    /// then nothing moved.
    /// </summary>
    [Theory]
    [InlineData("assets")]
    [InlineData("compiler")]
    [InlineData("analyzer")]
    [InlineData("read")]
    [InlineData("key")]
    public async Task AFileTheBuildReadsThatCannotBeRead_PutsItsProjectInDoubtNamingWhy_UntilItReads(string kind)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var logo = outside.Combine("logo.txt");
        File.WriteAllText(logo, "one\n");
        using var tree = new Tree(temp, [Project("App", Plain) with { Embedded = kind == "read" ? [logo] : [] }]);
        tree.Compiles();
        var app = temp.Combine("App", "App.csproj");
        var signing = outside.Combine("signing.snk");

        if (kind == "key")
        {
            File.WriteAllBytes(signing, CSharpTrees.StrongNameKey());
            tree.Build.Amends(app, arguments => [.. arguments, $"/keyfile:{signing}"]);
        }

        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;
        var (file, what) = kind switch
        {
            "assets" => (temp.Combine("App", "obj", "project.assets.json"), "its restore's assets"),
            "compiler" => (tree.Build.Compiler, "its compiler"),
            "read" => (logo, "a file its build reads"),
            "key" => (signing, "its key file"),
            _ => (tree.Build.RegexGenerator, "its analyzer"),
        };

        Assert.True(File.Exists(file));
        Assert.Empty(first["App/App.cs"].Extract.Dynamic);
        Assert.False(await tree.MovedAsync());

        tree.Files.Unreadable.Add(file);

        Assert.True(await tree.MovedAsync());

        var held = await tree.BindAsync();

        // Its properties and whether it is ready are one ask, its command line another. A restore's file held by another process
        // stands unlike anything it was, so whether the project is ready is asked again under the hold.
        Assert.Equal(Enumerable.Repeat(("msbuild", (string?)app), kind == "assets" ? 3 : 2), Started(tree, asked));
        Assert.Equal(
            new ExtractDynamic(1, $"its project 'App/App.csproj' is not compiled: {what} '{(kind == "assets" ? "App/obj/project.assets.json" : file)}' cannot be read: it is held by another process", CodeGraphResolverMarks.Unbound),
            held["App/App.cs"].Extract.Dynamic[0]);
        Assert.True(await tree.MovedAsync());

        tree.Files.Unreadable.Clear();
        asked = tree.Build.Started.Count;
        var again = await tree.BindAsync();

        // The record the held bind made names no build, so no listing of it is kept: its item types are listed again.
        Assert.Equal([("msbuild", app), ("msbuild", app), ("msbuild", app), ("msbuild", app), ("exec", temp.Combine("App"))], Started(tree, asked));
        Assert.Empty(again["App/App.cs"].Extract.Dynamic);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// The key file a build names by its name alone is the first of the folders its compiler looks at that holds it - the
    /// project's, then the one it writes its assembly to - and each folder looked at before it is found is an input of the
    /// project as the file itself is: one that comes to the output folder, then one that comes to the project's, asks the
    /// project again, told by a sync of another file's change; what stands past the first there is none.
    /// </summary>
    [Fact]
    public async Task AKeyFileNamedByItsNameAlone_IsTheFirstThere_AndEachFolderLookedAtBeforeItIsAnInput()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var app = temp.Combine("App", "App.csproj");
        string? written = null;
        tree.Build.Amends(app, arguments =>
        {
            written = CSharpCompilations.Parse(arguments, temp.Combine("App")).OutputDirectory;
            return [.. arguments, "/keyfile:signing.snk"];
        });
        var changed = new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal);
        await tree.BindAsync();
        Assert.False(await tree.MovedAsync(changed));
        Assert.NotEqual(temp.Combine("App"), written);
        Directory.CreateDirectory(written!);
        var (second, first) = (Path.Combine(written!, "signing.snk"), temp.Combine("App", "signing.snk"));

        File.WriteAllBytes(second, CSharpTrees.StrongNameKey());
        Assert.True(await AskedAgainAsync());

        File.WriteAllBytes(first, CSharpTrees.StrongNameKey());
        Assert.True(await AskedAgainAsync());

        // The compiler reads the one in the project's folder, and looks no further.
        File.WriteAllBytes(second, CSharpTrees.StrongNameKey());
        Assert.False(await AskedAgainAsync());

        // Whether a sync told of a change of Other's alone asks App of its build tool again; and none after it.
        async Task<bool> AskedAgainAsync()
        {
            tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "// more\n");
            var asked = await SyncedAsync();
            tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "// more\n");
            Assert.False(await SyncedAsync());
            return asked;
        }

        async Task<bool> SyncedAsync()
        {
            var asked = tree.Build.Started.Count;
            await tree.BindAsync(changed);
            return Started(tree, asked).Contains(("msbuild", app));
        }
    }

    /// <summary>
    /// A source whose path holds a space - an item of its build's command line, which the compiler task gives bare - is given
    /// to the run for the project's generators as that one argument, so the run compiles it and its generators run: no file
    /// of the project in doubt. Red where the run's response file holds it as it stands, a line the compiler splits at the
    /// space into two sources neither of which is there, so the run stops before the generators and every file of the
    /// project is said partly bound.
    /// </summary>
    [Fact]
    public async Task ASourceWhosePathHoldsASpace_IsGivenTheRunForTheGeneratorsWhole()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        tree.Edit("App/Two Words.cs", "namespace App;\npublic static class More { public static int Go() => Use.Go(); }\n");
        tree.Compiles();

        var bound = await tree.BindAsync();

        Assert.Single(tree.Build.Started, request => MsbuildDouble.Verb(request) == "exec");
        Assert.Empty(bound["App/App.cs"].Extract.Dynamic);
        Assert.Empty(bound["App/Two Words.cs"].Extract.Dynamic);
    }

    /// <summary>
    /// A reference that names by its path alone the file a project's build writes, whose record says it is not compiled - a
    /// file its own build reads cannot be read - is that project's all the same, as the build tool said it, its record keeping
    /// what its builds write: the referencing project is compiled without it, its file's doubt naming the project and why,
    /// never the old file there read as code outside - and met by a change of that project, which no project reference
    /// says, as its generators' run without it is; and the next bind asks again that project alone.
    /// </summary>
    [Fact]
    public async Task AReferenceByPathToTheFileOfAProjectNotCompiled_IsToNothingNamingIt_NeverTheOldFile()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", Making));
        var built = temp.Combine("Lib", "bin", "Debug", "net10.0", "Lib.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(built)!);
        File.WriteAllBytes(built, MsbuildDouble.Emit("Lib", Lib));
        using var tree = new Tree(temp, [Project("Lib", Lib, assemblies: [api]), Project("App", App, assemblies: [built])]);
        tree.Files.Unreadable.Add(api);
        var unread = $"the project 'Lib/Lib.csproj' it references: it is not compiled: its reference '{api}' cannot be read: it is held by another process";

        var bound = await tree.BindAsync();

        Assert.Equal([], Targets(bound["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Contains(
            bound["App/App.cs"].Extract.Dynamic,
            mark => mark.Kind == CodeGraphResolverMarks.InError
                && mark.Why.Contains(unread, StringComparison.Ordinal));
        Assert.Contains(
            new ExtractDynamic(1, $"its build for net10.0 is compiled without what its generators write: they ran without {unread}", CodeGraphResolverMarks.PartlyBound),
            bound["App/App.cs"].Extract.Dynamic);

        var asked = tree.Build.Started.Count;
        await tree.BindAsync();

        Assert.Equal([temp.Combine("Lib", "Lib.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// A reference by its path alone that no build of the repository is told to write - an old assembly of a project whose
    /// build the build tool cannot read, there from a build before - is that project's as it may be: the referencing project is
    /// compiled without it, its file's doubt naming the project and why, never the old file read as code outside. The doubt names
    /// the file from the tree's root, for another tree whose project has the same key serves it: red where it is said as the
    /// build tool gave it.
    /// </summary>
    [Fact]
    public async Task AReferenceByPathToTheOldOutputOfAProjectNotRead_IsToNothingNamingIt_NeverTheOldFile()
    {
        using var temp = new TempDirectory();
        var built = temp.Combine("Lib", "bin", "Debug", "net10.0", "Lib.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(built)!);
        File.WriteAllBytes(built, MsbuildDouble.Emit("Lib", Lib));
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, assemblies: [built])]);
        tree.Put("Lib/Lib.csproj", "not a project\n");

        var bound = await tree.BindAsync();

        Assert.Equal([], Targets(bound["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Contains(
            bound["App/App.cs"].Extract.Dynamic,
            mark => mark.Kind == CodeGraphResolverMarks.InError
                && mark.Why.Contains($"the project 'Lib/Lib.csproj' it references: it may write 'Lib/bin/Debug/net10.0/Lib.dll', which none of its builds tells; it is not compiled: ", StringComparison.Ordinal));
    }

    /// <summary>
    /// A reference that names by its path alone a copy a build makes of another project's assembly (copy-local, as a
    /// <c>HintPath</c> into another project's output folder names it) is the compilation of the project whose build writes the
    /// file copied - never the bytes of the copy there, however old.
    /// </summary>
    [Fact]
    public async Task AReferenceByPathToACopyABuildMakes_IsTheCompilationOfTheProjectWhoseOutputItCopies_NeverTheCopysBytes()
    {
        using var temp = new TempDirectory();
        var copy = temp.Combine("Tool", "bin", "Debug", "net10.0", "Lib.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.WriteAllBytes(copy, MsbuildDouble.Emit("Lib", "namespace Lib;\npublic static class Thing { public static int Old() => 1; }\n"));
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("Tool", Other, references: ["Lib"]), Project("App", App, assemblies: [copy])]);

        var bound = await tree.BindAsync();

        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], Targets(bound["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.DoesNotContain(bound["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.InError);
    }

    /// <summary>
    /// A build of a project of the tree - the reference assembly it writes where the build tool says a project that
    /// references it is given it - moves nothing the resolver read: that assembly is its project's, keyed by what the project
    /// compiles, so nothing is asked of the build tool again and nothing bound again.
    /// </summary>
    [Fact]
    public async Task ABuildOfAProjectOfTheTree_MovesNothingTheResolverRead()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;
        var built = temp.Combine("Lib", "obj", "Debug", "net10.0", "ref", "Lib.dll");

        Directory.CreateDirectory(Path.GetDirectoryName(built)!);
        File.WriteAllBytes(built, MsbuildDouble.Emit("Lib", Lib));

        Assert.False(await tree.MovedAsync());

        var second = await tree.BindAsync();

        Assert.Equal(asked, tree.Build.Started.Count);
        Assert.All(first, file => Assert.Same(file.Value.Extract, second[file.Key].Extract));
    }

    /// <summary>
    /// A build file of the tree that moved asks the build tool again only of the projects whose build may read it - a
    /// project's file, of its own project and of each project whose builds reference it, whose evaluation of it gives what
    /// they are given - never of another; and binds none of them again where what it answers held: the key holds what the
    /// build tool answers, never the build files' blobs.
    /// </summary>
    [Fact]
    public async Task AProjectFileThatMoved_AsksAgainOnlyTheProjectsWhoseBuildReadsIt_AndBindsAgainNoneWhoseAnswerHeld()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put("Other/Other.csproj", tree.Text("Other/Other.csproj").Replace("</Project>", "  <!-- moved -->\n</Project>", StringComparison.Ordinal));
        var other = await tree.BindAsync();

        Assert.Equal([temp.Combine("Other", "Other.csproj")], Asked(tree, asked));
        Assert.All(first, file => Assert.Same(file.Value.Extract, other[file.Key].Extract));

        asked = tree.Build.Started.Count;
        tree.Put("Lib/Lib.csproj", tree.Text("Lib/Lib.csproj").Replace("</Project>", "  <!-- moved -->\n</Project>", StringComparison.Ordinal));
        var lib = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Lib", "Lib.csproj")], Asked(tree, asked));
        Assert.All(first, file => Assert.Same(file.Value.Extract, lib[file.Key].Extract));
    }

    /// <summary>
    /// A file of a project's folder that is no C# source - one its build's globs may take as an item, or a step of it read to
    /// write a source - asks the build tool again of that project as it comes and as it moves, and of no other; and binds
    /// nothing again where what it answers held.
    /// </summary>
    [Fact]
    public async Task AFileOfAProjectsFolderThatIsNoSource_AsksItsProjectAgainAsItComesAndMoves_AndNoOther()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put("App/Strings.resx", "<root />\n");
        var added = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
        Assert.All(first, file => Assert.Same(file.Value.Extract, added[file.Key].Extract));

        asked = tree.Build.Started.Count;
        tree.Put("App/Strings.resx", "<root><data name=\"Moved\" /></root>\n");
        var moved = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
        Assert.All(first, file => Assert.Same(file.Value.Extract, moved[file.Key].Extract));
    }

    /// <summary>
    /// A build file a build finds by the folders of what it compiles - the SDK's choice, an analyzer configuration, a NuGet
    /// configuration - at the tree's root, above every project, and a props file, which any project may import, ask the
    /// build tool again of every project as they come.
    /// </summary>
    [Theory]
    [InlineData("global.json")]
    [InlineData(".editorconfig")]
    [InlineData("NuGet.Config")]
    [InlineData("Directory.Build.props")]
    public async Task ABuildFileAboveEveryProjectThatCame_AsksTheBuildToolAgainOfEveryProject(string name)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put(name, "\n");
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// An analyzer configuration above every project edited where it stands - no file coming or going, which is all the probe
    /// of the SDK's discovery of them tells - asks the build tool again of every project, by its blob: what the compiler and
    /// its generators read of it moved.
    /// </summary>
    [Theory]
    [InlineData(".editorconfig")]
    [InlineData(".globalconfig")]
    public async Task AnAnalyzerConfigurationAboveEveryProjectEdited_AsksTheBuildToolAgainOfEveryProject(string name)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put(name, "root = true\n");
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put(name, "root = true\n\n[*.cs]\nindent_size = 4\n");
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// What the build tool reads to evaluate a project beside its imports - global.json, by which the SDK resolvers find an
    /// import an <c>Sdk</c> attribute names, and what its response file gives the evaluation, a global property it sets -
    /// moving above every project lists every project's item types again; then nothing is listed until something moves. A
    /// global.json the host cannot read as JSON is a failure asked again at each sync, so the row's is one it reads.
    /// </summary>
    [Theory]
    [InlineData("global.json", "{}\n", "{ }\n")]
    [InlineData("Directory.Build.rsp", "-p:_Row=1\n", "-p:_Row=2\n")]
    public async Task AFileTheBuildToolEvaluatesByThatMoved_ListsEveryProjectsItemTypesAgain(string name, string before, string after)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put(name, before);
        await tree.BindAsync();

        tree.Put(name, after);
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A project below two global.json files - one in its own folder, one at the tree's root - is listed by the nearest
    /// alone, as the host and the SDK resolvers read it: an edit of the outer one lists again the item types of the projects
    /// it is the nearest of alone, never of one a nearer one stands in front of; an edit of the nearer lists that project's.
    /// </summary>
    [Fact]
    public async Task AnEditOfAGlobalJsonFartherUpThanAProjectsNearest_ListsNothingOfThatProjectAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("global.json", "{}\n");
        tree.Put("App/global.json", "{}\n");
        await tree.BindAsync();

        tree.Put("global.json", "{ }\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("Other", "Other.csproj")], Listed());

        tree.Put("App/global.json", "{ }\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Listed());

        // The projects whose item types the build tool was asked to list since the last clear, in order.
        IReadOnlyList<string> Listed() => [.. tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal)];
    }

    /// <summary>
    /// What a project's bind is keyed by of global.json is the one the host and the SDK resolvers find for its build alone -
    /// the nearest, looking from its project's folder up - through each of its listings' key: an edit of one farther up, or
    /// of one in a folder of what it compiles that is not its project's, which neither reads for it, asks nothing of it
    /// again, its listing or its bind; an edit of its nearest asks it alone.
    /// </summary>
    [Fact]
    public async Task AGlobalJsonNoBuildOfAProjectFinds_AsksNothingOfItAgain_AndTheOneItsBuildFindsAsksItAlone()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain, additional: ["Shared/words.txt"]), Project("Other", Other)]);
        tree.Put("Shared/words.txt", "one\n");
        tree.Put("Shared/global.json", "{}\n");
        tree.Put("global.json", "{}\n");
        tree.Put("App/global.json", "{}\n");
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put("Shared/global.json", "{ }\n");
        tree.Put("global.json", "{ }\n");
        await tree.BindAsync();

        Assert.Equal([temp.Combine("Other", "Other.csproj")], Asked(tree, asked));

        asked = tree.Build.Started.Count;
        tree.Put("App/global.json", "{ }\n");
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// A project asked again where its build names another compiler folder - an SDK of another release, installed beside the
    /// one it was listed under before it was listed, so nothing the SDK reads moves, no file of the tree moved - lists its
    /// item types again under it: a listing is kept under the compiler folder it was listed under alone, as one SDK's imports
    /// declare what another's need not. Then nothing is listed until something moves.
    /// </summary>
    [Fact]
    public async Task AProjectAskedAgainUnderAnotherSdksCompilerFolder_ListsItsItemTypesAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var next = Path.Combine(Path.GetDirectoryName(tree.Build.RoslynTargetsPath)!, "Roslyn-next");
        Directory.CreateDirectory(Path.Combine(next, "bincore"));
        tree.Compiles();
        await tree.BindAsync();

        // The build names the other SDK's compiler folder, the old SDK's compiler rewritten in place so each project is asked
        // again; its imports, outside the tree, are where they were.
        var old = tree.Build.Compiler;
        tree.Build.RoslynTargetsPath = next;
        tree.Compiles();
        File.WriteAllBytes(old, CSharpAssemblyIdsTests.WithModuleVersionId(File.ReadAllBytes(old), CSharpAssemblyIdsTests.Renewed));
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// An SDK installed beside the one a project was listed under - a folder coming in its dotnet root's <c>sdk</c> folder,
    /// which a global.json rolling forward may choose, nothing of the tree moved - lists every project's item types again, no
    /// build tool run to tell it; one removed there alike. Then nothing is asked until something moves.
    /// </summary>
    [Fact]
    public async Task AnSdkInstalledBesideTheOneAProjectWasListedUnder_ListsItsItemTypesAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        await tree.BindAsync();

        var beside = Path.Combine(tree.Build.DotnetRoot, "sdk", "10.0.999");
        Directory.CreateDirectory(beside);
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);

        Directory.Delete(beside);
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// What the SDK's workload resolver reads below the dotnet root the build tool told - a manifest's version coming, a
    /// manifest rewritten in place, a workload set written or rewritten, an install state written or rewritten, a pack or a pack's version
    /// installed - lists every project's item types again, no build tool run to tell it, nothing of the tree moved; nothing
    /// moving there lists none.
    /// </summary>
    [Fact]
    public async Task WhatTheWorkloadResolverReadsMoving_ListsEveryProjectAgain_AndNothingMovingListsNone()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        var root = tree.Build.DotnetRoot;
        var manifest = Path.Combine(root, "sdk-manifests", "10.0.100", "microsoft.net.sdk.android");
        var state = Path.Combine(root, "metadata", "workloads", "X64", "10.0.100", "InstallState", "default.json");
        var set = Path.Combine(root, "sdk-manifests", "10.0.100", "workloadsets", "10.0.100.1", "baseline.workloadset.json");
        Put(Path.Combine(manifest, "36.0.0", "WorkloadManifest.json"), "{}");
        await tree.BindAsync();

        foreach (var change in new Action[]
        {
            () => Put(Path.Combine(manifest, "36.1.0", "WorkloadManifest.json"), "{}"),
            () => Put(Path.Combine(manifest, "36.1.0", "WorkloadManifest.json"), "{ \"version\": \"36.1.0\" }"),
            () => Put(set, "{}"),
            () => Put(set, "{ \"microsoft.net.sdk.android\": \"36.1.0/10.0.100\" }"),
            () => Put(state, "{}"),
            () => Put(state, "{ \"useWorkloadSets\": true }"),
            () => Directory.CreateDirectory(Path.Combine(root, "packs", "Microsoft.Android.Sdk.Windows", "36.0.0")),
            () => Directory.CreateDirectory(Path.Combine(root, "packs", "Microsoft.Android.Sdk.Windows", "36.1.0")),
        })
        {
            change();
            tree.Build.Started.Clear();
            await tree.BindAsync();

            Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

            tree.Build.Started.Clear();
            await tree.BindAsync();

            Assert.Empty(tree.Build.Started);
        }

        static void Put(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
        }
    }

    /// <summary>
    /// An SDK installed in a folder the tree's global.json names to look for one in (its <c>sdk.paths</c>, read as the host
    /// reads it, a comment and a trailing comma among it) - which the host may choose, nothing of the tree moved - lists every
    /// project's item types again, no build tool run to tell it. Then nothing is asked until something moves.
    /// </summary>
    [Fact]
    public async Task AnSdkInstalledInAFolderTheTreesGlobalJsonNames_ListsEveryProjectAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        tree.Put("global.json", "{\n  // the repository's own SDKs\n  \"sdk\": { \"paths\": [ \".dotnet\", ], },\n}\n");
        await tree.BindAsync();

        Directory.CreateDirectory(temp.Combine(".dotnet", "sdk", "10.0.999"));
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// The folders a global.json names to look for an SDK in are each from its own folder, <c>$host$</c> the dotnet root of
    /// the <c>dotnet</c> run - asked only where it is named, and why it cannot be told said - none where it names none; one
    /// that does not read as JSON is said so, and one that names a folder no path is - a null character in it - is said so,
    /// naming it, never thrown.
    /// </summary>
    [Fact]
    public void TheFoldersAGlobalJsonNames_AreFromItsFolder_ItsHostTheRootOfTheDotnetRun()
    {
        var folder = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "repository"));
        var file = Path.Combine(folder, "global.json");
        var elsewhere = Path.GetFullPath(Path.Combine(Path.GetTempPath(), "elsewhere"));
        var asked = 0;

        var (folders, why) = CSharpSdkReads.Searched(file, $"{{ \"sdk\": {{ \"paths\": [ \".dotnet\", \"$host$\", {System.Text.Json.JsonSerializer.Serialize(elsewhere)} ] }} }}", () =>
        {
            asked++;
            return ("host-root", null);
        });

        Assert.Null(why);
        Assert.Equal([Path.Combine(folder, ".dotnet"), "host-root", elsewhere], folders);
        Assert.Equal(1, asked);

        (folders, why) = CSharpSdkReads.Searched(file, "{ \"sdk\": { \"version\": \"10.0.100\" } }", () => throw new InvalidOperationException("the host is asked where none is named"));

        Assert.Null(why);
        Assert.NotNull(folders);
        Assert.Empty(folders);

        (folders, why) = CSharpSdkReads.Searched(file, "{ \"sdk\": { \"paths\": [ \"$host$\" ] } }", () => (null, "no 'dotnet' is found to run"));

        Assert.Null(folders);
        Assert.Equal($"its global.json '{file}' names the dotnet root the build tool is run from ($host$), which cannot be told now: no 'dotnet' is found to run", why);

        (folders, why) = CSharpSdkReads.Searched(file, "{ \"sdk\": ", () => (null, null));

        Assert.Null(folders);
        Assert.StartsWith($"its global.json '{file}' does not read as JSON: ", why, StringComparison.Ordinal);

        (folders, why) = CSharpSdkReads.Searched(file, "{ \"sdk\": { \"paths\": [ \".dotnet\", \"a\\u0000b\" ] } }", () => (null, null));

        Assert.Null(folders);
        Assert.StartsWith($"its global.json '{file}' names 'a\\0b' to look for an SDK in, which is no path: ", why, StringComparison.Ordinal);
    }

    /// <summary>
    /// The files of the toolset's own an evaluation can import are each <c>.props</c>, <c>.targets</c> and <c>.tasks</c> of
    /// the SDKs, the workload manifests and the packs below each dotnet root - the running <c>dotnet</c>'s, one its
    /// global.json names, the user's own and one a variable names -, and of each folder a variable names for them; and none is
    /// told where the running one's root holds no SDK, or a folder among them is a link, whose files no listing names. Red
    /// where one of them is left out: what it gives a property is then taken for nothing.
    /// </summary>
    [Fact]
    public void TheToolsetsOwnFiles_AreEachBelowARootOrAFolderNamed_AndNoneWhereTheyCannotAllBeTold()
    {
        using var temp = new TempDirectory();
        var files = new HarnessFactory().FileSystem;
        var variables = new Dictionary<string, string>
        {
            [CSharpSdkReads.CliHome] = temp.Combine("home"),
            [CSharpSdkReads.ManifestRoots] = temp.Combine("manifests"),
            [CSharpSdkReads.PackRoots] = temp.Combine("more"),
            ["DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR"] = temp.Combine("resolver"),
            ["DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR"] = temp.Combine("sdks"),
            ["MSBuildSDKsPath"] = temp.Combine("path"),
            ["MSBuildExtensionsPath"] = temp.Combine("extensions"),
        };
        string[] read =
        [
            "dotnet/sdk/1/a.props", "dotnet/sdk-manifests/1/a/b.targets", "dotnet/packs/a/c.tasks", "named/sdk/2/d.props", "home/.dotnet/packs/a/e.targets",
            "manifests/f.targets", "more/packs/a/g.props", "resolver/sdk/3/h.props", "sdks/a/i.props", "path/a/j.props", "extensions/k.props",
        ];

        string Made(string path) => files.ResolveLinks(temp.WriteFile(Path.Combine(path.Split('/'))));

        foreach (var other in new[] { "dotnet/sdk/1/a.dll", "dotnet/shared/a.props", "home/a.props" })
        {
            _ = Made(other);
        }

        var made = read.Select(Made).Order(StringComparer.Ordinal).ToList();
        (IReadOnlyList<string>? Files, string? Why) Imported(string root) => CSharpSdkReads.Imported(files, [temp.Combine(root), temp.Combine("named")], variables.GetValueOrDefault);

        Assert.Equal(made, Imported("dotnet").Files?.Order(StringComparer.Ordinal));
        Assert.Null(Imported("dotnet").Why);
        Assert.Equal((null, $"no SDK is installed in '{temp.Combine("home")}', where its 'dotnet' is"), Imported("home"));

        TestLinks.DirectoryLink(temp.Combine("dotnet", "packs", "linked"), temp.Combine("named"));
        Assert.Equal((null, $"'{files.ResolveLinks(temp.Combine("dotnet", "packs"))}{Path.DirectorySeparatorChar}linked' is a link, so what is in the folder it leads to is not told"), Imported("dotnet"));
        TestLinks.RemoveDirectoryLink(temp.Combine("dotnet", "packs", "linked"));
    }

    /// <summary>
    /// The variables that choose the SDK's folders - the MSBuild SDK resolver's and those the CLI passes on to MSBuild - key a
    /// listing by their values, as the workload resolver's do.
    /// </summary>
    [Theory]
    [InlineData("DOTNET_MSBUILD_SDK_RESOLVER_CLI_DIR")]
    [InlineData("DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR")]
    [InlineData("DOTNET_MSBUILD_SDK_RESOLVER_SDKS_VER")]
    [InlineData("MSBuildSDKsPath")]
    [InlineData("MSBuildExtensionsPath")]
    public void TheVariablesThatChooseTheSdksFolders_KeyAListingByTheirValues(string name)
    {
        Assert.NotEqual(Keyed(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)), Keyed(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [name] = $"{name}=elsewhere" }));
        Assert.NotEqual(Keyed(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [name] = $"{name}=one" }), Keyed(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [name] = $"{name}=two" }));

        // The key the SDK's reads make of a dotnet root at D with nothing there, under the variables given.
        static string Keyed(IReadOnlyDictionary<string, string> variables)
        {
            var key = new StringBuilder();
            Assert.Null(CSharpSdkReads.Key(key, "D", [], variables, _ => ("absent", null), _ => (null, null)));
            return key.ToString();
        }
    }

    /// <summary>
    /// The workload resolver's variables key a listing by their values, and the roots they name are read as the resolver
    /// reads them: the roots of packs before the dotnet root's, the roots of manifests before its own - its own left out
    /// where the variable says so; each variable by its name in any case on Windows and in its own case elsewhere, as the
    /// system tells names apart.
    /// </summary>
    [Fact]
    public void TheWorkloadResolversVariables_KeyAListingByTheirValues_AndTheRootsTheyNameAreRead()
    {
        var looked = new List<string>();
        var none = Keyed(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase));

        Assert.Equal([Path.Combine("D", "sdk", "*"), Path.Combine("D", "metadata", "workloads", "*"), Path.Combine("D", "sdk-manifests", "*"), Path.Combine("D", "packs", "*")], looked);
        Assert.NotEqual(none, Keyed(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["MSBuildEnableWorkloadResolver"] = "MSBuildEnableWorkloadResolver=false" }));

        looked.Clear();
        Keyed(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            [CSharpSdkReads.PackRoots] = $"{CSharpSdkReads.PackRoots}=P",
            [CSharpSdkReads.ManifestRoots] = $"{CSharpSdkReads.ManifestRoots}=M",
            [CSharpSdkReads.IgnoreDefaultRoots] = $"{CSharpSdkReads.IgnoreDefaultRoots}=1",
        });

        Assert.Equal([Path.Combine("D", "sdk", "*"), Path.Combine("D", "metadata", "workloads", "*"), Path.Combine("M", "*"), Path.Combine("P", "packs", "*"), Path.Combine("D", "packs", "*")], looked);

        looked.Clear();
        Keyed(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [CSharpSdkReads.PackRoots] = $"{CSharpSdkReads.PackRoots.ToLowerInvariant()}=P" });

        Assert.Equal(OperatingSystem.IsWindows(), looked.Contains(Path.Combine("P", "packs", "*")));

        // The key the SDK's reads make of a dotnet root at D with nothing there, under the variables given.
        string Keyed(IReadOnlyDictionary<string, string> variables)
        {
            var key = new StringBuilder();
            Assert.Null(CSharpSdkReads.Key(key, "D", [], variables, path =>
            {
                looked.Add(path);
                return ("absent", null);
            }, _ => (null, null)));
            return key.ToString();
        }
    }

    /// <summary>
    /// The global.json the host finds for a project - looking from its folder up, past the tree's root, the nearest that is a
    /// file, one the tree does not hold among them - keys the listing of each project below it: one written above the root,
    /// an SDK installed in a folder it names, and it rewritten list every project again; one written at a project's folder
    /// that the tree does not hold lists that project alone, and the one above taken away then lists only the other, whose
    /// look now goes past it; one that cannot be read lists its project again at each sync until it can be. Then nothing is
    /// asked until something moves.
    /// </summary>
    [Fact]
    public async Task AGlobalJsonTheHostFindsPastTheTreesRoot_OrOneTheTreeDoesNotHold_KeysEachListingBelowIt()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)], root: "repo");
        var (app, other) = (temp.Combine("repo", "App", "App.csproj"), temp.Combine("repo", "Other", "Other.csproj"));
        var above = temp.Combine("global.json");
        var unheld = temp.Combine("repo", "App", "global.json");
        await tree.BindAsync();

        foreach (var (change, listed) in new (Action Change, string[] Listed)[]
        {
            (() => File.WriteAllText(above, "{ \"sdk\": { \"paths\": [ \".dotnet\" ] } }"), [app, other]),
            (() => Directory.CreateDirectory(temp.Combine(".dotnet", "sdk", "10.0.999")), [app, other]),
            (() => File.WriteAllText(above, "{ \"sdk\": { \"paths\": [ ] } }"), [app, other]),
            (() => File.WriteAllText(unheld, "{ }"), [app]),
            (() => File.Delete(above), [other]),
        })
        {
            change();

            Assert.Equal(listed, await ListedAsync());
            Assert.Empty(await ListedAsync());
        }

        tree.Files.Unreadable.Add(unheld);

        Assert.Equal([app], await ListedAsync());
        Assert.Equal([app], await ListedAsync());

        tree.Files.Unreadable.Clear();

        Assert.Equal([app], await ListedAsync());
        Assert.Empty(await ListedAsync());

        // Each project a sync's bind lists, by its full path, in order.
        async Task<string[]> ListedAsync()
        {
            tree.Build.Started.Clear();
            await tree.BindAsync();
            return [.. tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// Of a tree reached through a link, the global.json that keys each listing is the one the host finds from where the link
    /// leads, and the one the build tool's SDK resolver finds above the link, as the project's path is spelled: either
    /// written, rewritten or taken away lists every project again, as does an SDK installed in the folder either names
    /// (<c>sdk.paths</c>), and nothing is asked until one moves.
    /// </summary>
    [Fact]
    public async Task ATreeReachedThroughALink_IsKeyedByTheGlobalJsonAboveWhereItLeads_AndByTheOneAboveTheLink()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows starts a process in the folder as it is spelled.");
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("data", "repo"));
        Directory.CreateDirectory(temp.Combine("work"));
        Directory.CreateSymbolicLink(temp.Combine("work", "linked"), temp.Combine("data", "repo"));
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)], root: "work/linked");
        string[] both = [temp.Combine("work", "linked", "App", "App.csproj"), temp.Combine("work", "linked", "Other", "Other.csproj")];
        var (led, spelled) = (temp.Combine("data", "global.json"), temp.Combine("work", "global.json"));
        await tree.BindAsync();
        Assert.Empty(await ListedAsync());

        foreach (var change in new Action[]
        {
            () => File.WriteAllText(led, "{ }"),
            () => File.WriteAllText(spelled, "{ }"),
            () => File.WriteAllText(led, "{ \"sdk\": { \"paths\": [ \".dotnet\" ] } }"),
            () => File.WriteAllText(spelled, "{ \"sdk\": { \"paths\": [ \".dotnet\" ] } }"),
            () => Directory.CreateDirectory(temp.Combine("data", ".dotnet", "sdk", "10.0.998")),
            () => Directory.CreateDirectory(temp.Combine("work", ".dotnet", "sdk", "10.0.999")),
            () => File.Delete(led),
            () => File.Delete(spelled),
        })
        {
            change();

            Assert.Equal(both, await ListedAsync());
            Assert.Empty(await ListedAsync());
        }

        // Each project a sync's bind lists, by its full path, in order.
        async Task<string[]> ListedAsync()
        {
            tree.Build.Started.Clear();
            await tree.BindAsync();
            return [.. tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal)];
        }
    }

    /// <summary>
    /// What the SDK reads beside a project's imports - the global.json the host finds, and what the SDK reads under the dotnet
    /// root and the folders it names - is read once a sync for each dotnet root and global.json, however many projects it
    /// keys: a tree of n, 2n and 3n projects reads its global.json alike.
    /// </summary>
    [Fact]
    public async Task WhatTheSdkReads_IsReadOnceASyncForEachDotnetRootAndGlobalJson_HoweverManyProjectsItKeys()
    {
        var read = new Dictionary<int, int>();

        foreach (var size in new[] { 4, 8, 12 })
        {
            using var temp = new TempDirectory();
            var names = Enumerable.Range(0, size).Select(at => $"p{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}").ToList();
            using var tree = new Tree(temp, [.. names.Select(name => Project(name, Chained(name)))]);
            tree.Put("global.json", "{ \"sdk\": { \"paths\": [ \".dotnet\" ] } }");
            await tree.BindAsync();

            read[size] = tree.Files.Opens.Count(path => Path.GetFileName(path) == "global.json");
        }

        Assert.True(read[4] > 0);
        Assert.Equal(read[4], read[8]);
        Assert.Equal(read[4], read[12]);
    }

    /// <summary>
    /// A folder of the SDK's that cannot be listed leaves every listing unkeyed - listed again at each sync, never kept by
    /// what the folder held before - as a value of the registry that cannot be read does: one rule of a read that cannot be
    /// told. Listable again, each is listed once more, then kept.
    /// </summary>
    [Fact]
    public async Task AFolderOfTheSdksThatCannotBeListed_ListsEveryProjectAgainAtEachSync_UntilItCanBe()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        await tree.BindAsync();

        tree.Files.Unlistable.Add(Path.Combine(tree.Build.DotnetRoot, "sdk"));

        for (var sync = 0; sync < 2; sync++)
        {
            tree.Build.Started.Clear();
            await tree.BindAsync();

            Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        }

        tree.Files.Unlistable.Clear();
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A props or targets file of the tree coming where none was - at a path an SDK's resolver may find by, which no look of
    /// an evaluation tells - lists every project's item types again; edited where it stands, imported by none, it asks each
    /// project again by its blob, but lists none: which a project imports is the paths there are, not what one holds. Then
    /// nothing is listed until something moves.
    /// </summary>
    [Fact]
    public async Task APropsFileComingWhereNoneWas_ListsEveryProjectsItemTypesAgain_OneEditedThatNoneImports_ListsNone()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();

        tree.Put("sdks/Local.Sdk/Sdk/Sdk.props", "<Project />\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Put("sdks/Local.Sdk/Sdk/Sdk.props", "<Project>\n  <PropertyGroup />\n</Project>\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A change of a response file the build tool reads that sets nothing an evaluation or a restore reads - a comment,
    /// verbosity, a logger and its log, a target, the node count, node reuse - asks no project again: no run of the build
    /// tool the graph starts reads the file itself, its restore's among them, each given what it gives them alone. A change
    /// of what it gives a restore alone - a restore's own property - asks each project again, without listing its item types
    /// again. Then nothing is asked until something moves.
    /// </summary>
    [Fact]
    public async Task AResponseFilesChangeThatSetsNothingTheEvaluationReads_AsksNoProjectAgain_OneOfARestoresAlone_ListsNone()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        tree.Put("Directory.Build.rsp", "-p:_Row=1\n");
        await tree.BindAsync();

        tree.Put("Directory.Build.rsp", "# what is evaluated stays\n-p:_Row=1 -v:q -bl -fl -t:Pack -m:2 -nr:false\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);

        tree.Put("Directory.Build.rsp", "-p:_Row=1 -rp:_Restoring=1\n");
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);
        Assert.Equal(projects, tree.Build.Started.Where(Readies).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        Assert.All(tree.Build.Started.Where(Readies), request => Assert.Equal("-Property:_Restoring=1", MsbuildDouble.Given(request)[6]));
        Assert.Equal(
            projects,
            tree.Build.Started.Where(request => request.Arguments[^1] == "-getProperty:RoslynTargetsPath" && !Readies(request) && MsbuildDouble.Given(request)[6] == "-Property:_Row=1").Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A response file the build tool reads above the tree's root - the nearest above a project, wherever it is - keys each
    /// project by what it gives the evaluation: a global property it sets moving asks each project again and lists its item
    /// types again, each run given the property as it is now, though no file of the tree moved; then nothing is asked until
    /// something moves.
    /// </summary>
    [Fact]
    public async Task AResponseFileAboveTheTreesRoot_KeysEachProjectByWhatItGivesTheEvaluation()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)], root: "repo");
        File.WriteAllText(temp.Combine("Directory.Build.rsp"), "-p:_Row=1\n");
        await tree.BindAsync();

        File.WriteAllText(temp.Combine("Directory.Build.rsp"), "-p:_Row=2\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("repo", "App", "App.csproj"), temp.Combine("repo", "Other", "Other.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        Assert.All(tree.Build.Started.Where(request => MsbuildDouble.Verb(request) == "msbuild"), request => Assert.Equal("-Property:_Row=2", MsbuildDouble.Given(request)[6]));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// What the build tool refuses in a response file it reads unasked - a switch it does not know - leaves each project's
    /// listing never kept, each file of each project saying which and where at its first line - that the build is read
    /// without it, where a build of it stops, never a path the tool cannot watch - what else the file gives
    /// given each run still: never cached, each project asked again at the next sync and listed again, whatever moved, each
    /// file saying what it refuses as it is then; and kept again once the file gives nothing refused, a change that gives
    /// no run anything then asking nothing.
    /// </summary>
    [Fact]
    public async Task ASwitchTheBuildToolDoesNotKnow_InAResponseFile_LeavesEachListingNeverKept_SayingWhich()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        ExtractDynamic[] marked = [new(1, "its build for net10.0 is read without what its build tool refuses - its response file 'Directory.Build.rsp' gives '-frobnicate', a switch the build tool does not know - which stops a build of it before it begins", CodeGraphResolverMarks.PartlyBound)];
        tree.Put("Directory.Build.rsp", "-p:_Row=1 -frobnicate\n");

        var refused = await tree.BindAsync();

        Assert.Equal(marked, refused["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.Equal(marked, refused["Other/Other.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.All(tree.Build.Started.Where(request => MsbuildDouble.Verb(request) == "msbuild"), request => Assert.Equal("-Property:_Row=1", MsbuildDouble.Given(request)[6]));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Put("Directory.Build.rsp", "-p:_Row=2 -frobnicated -v:q\n");
        tree.Build.Started.Clear();
        var moved = await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        Assert.Equal(
            [marked[0] with { Why = marked[0].Why.Replace("'-frobnicate'", "'-frobnicated'", StringComparison.Ordinal) }],
            moved["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));

        tree.Put("Directory.Build.rsp", "-p:_Row=1 -v:q\n");
        var kept = await tree.BindAsync();

        Assert.DoesNotContain(kept["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(kept["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Put("Directory.Build.rsp", "-p:_Row=1 -v:q -bl\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);
    }

    /// <summary>
    /// Every run of the build tool the graph starts - its restore too - reads no response file itself, so none names a target
    /// it runs or a log it writes in the tree, and is given, before what it asks, what they give its evaluation - a global
    /// property, the toolset, whether the build is interactive, a graph build as the property each project of one is
    /// evaluated with, but of a restore's, which MSBuild never restores as one - and nothing else of them: no logger, no
    /// log, no target, no restore, no verbosity, no count of nodes and no node kept: each run about a project works in its own process alone. A run that writes the dependency graph a restore restores from is given what
    /// a restore is; what it read of the project is then not the build's, which is read again. The plain project of calls of
    /// the machine is given none, each property a call reads given it.
    /// </summary>
    [Fact]
    public async Task EveryRunOfTheBuildTool_ItsRestoreToo_ReadsNoResponseFileItself_AndIsGivenWhatTheyGiveItsEvaluation()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkTargetsMore = Asking;
        tree.Build.Machine[OnWindows] = "True";
        tree.Build.Machine[SdkOf(string.Empty)] = string.Empty;
        tree.Put("Directory.Build.rsp", "-p:_Row=1 -bl -fl -t:Pack -v:q -restore -m:8 -nr:true\n-tv:Current -interactive:false -graph\n");
        string[] restored = ["-Property:_Row=1", "-ToolsVersion:Current", "-Interactive:false"];
        string[] carried = ["-Property:IsGraphBuild=true", .. restored];
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];

        await tree.BindAsync();

        var runs = tree.Build.Started.Where(request => MsbuildDouble.Verb(request) == "msbuild").ToList();
        var restores = tree.Build.Started.Where(Restores).ToList();
        Assert.Contains(runs, Machines);
        Assert.Contains(runs, Passes);
        Assert.Contains(runs, Preprocesses);
        Assert.Contains(runs, Compiles);
        Assert.Single(restores);
        Assert.Equal(projects, tree.Build.RestoresOf.Order(StringComparer.Ordinal));
        Assert.All(restores, request => Assert.Equal(["-nologo", "-noAutoResponse", "-t:Restore", .. restored], request.Arguments.Skip(2).Take(restored.Length + 3)));
        Assert.All(restores, request => Assert.Equal(["-RestoreProperty:_Row=1"], request.Arguments.Skip(restored.Length + 5).Take(1)));
        Assert.All(restores, request =>
        {
            var (global, own) = (request.Arguments[^5], request.Arguments[^4]);
            Assert.Equal(["-Property:RestoreRecursive=false", "-RestoreProperty:RestoreRecursive=false", "-getProperty:MSBuildProjectFullPath"], request.Arguments.TakeLast(3));
            Assert.Equal(restored.Length + 11, request.Arguments.Count);
            Assert.StartsWith("-Property:RestoreSources=", global, StringComparison.Ordinal);
            Assert.Equal($"-RestoreProperty:{global["-Property:".Length..]}", own);
        });
        Assert.All(runs, request => Assert.Equal(["-nologo", "-nodeReuse:false", "-maxcpucount:1", "-noAutoResponse"], MsbuildDouble.Given(request).Skip(2).Take(4)));
        Assert.All(runs, request => Assert.DoesNotContain(MsbuildDouble.Given(request).Skip(6), argument => argument.StartsWith("-m:", StringComparison.OrdinalIgnoreCase) || argument.StartsWith("-maxcpucount", StringComparison.OrdinalIgnoreCase) || argument.StartsWith("-n", StringComparison.OrdinalIgnoreCase)));
        Assert.Equal(projects, runs.Where(Readies).Select(request => MsbuildDouble.Given(request)[1]).Distinct().Order(StringComparer.Ordinal));
        Assert.All(runs.Where(Readies), request => Assert.Equal([.. restored, "-t:GenerateRestoreGraphFile"], MsbuildDouble.Given(request).Skip(6).Take(restored.Length + 1)));
        Assert.All(runs.Where(request => !Machines(request) && !Readies(request)), request => Assert.Equal(carried, MsbuildDouble.Given(request).Skip(6).Take(carried.Length)));
        Assert.Equal(projects, runs.Where(request => request.Arguments[^1] == "-getProperty:RoslynTargetsPath" && !Readies(request)).Select(request => MsbuildDouble.Given(request)[1]).Distinct().Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A restore's own properties a response file the build tool reads gives (<c>-restoreProperty</c>) are given the restore
    /// alone - and each run that writes the dependency graph a restore restores from as global properties in place of every
    /// global property the files give, as MSBuild restores by them alone - never another run; and where the restore's
    /// packages come from is given as one of them too, after what the files give, so the graph's choice wins over a source
    /// the files name; a property the files give that a run of the graph's sets of its own gives way to the run's alike.
    /// </summary>
    [Fact]
    public async Task ARestoresOwnPropertyInAResponseFile_IsGivenItsRestoreAlone_TheGraphsChoiceOfSourcesWinning()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("Directory.Build.rsp", "-p:_Row=1 -rp:_Restoring=1 -graph -p:RestoreSources=elsewhere -p:TargetFramework=net8.0\n");
        string[] restored = ["-Property:_Row=1", "-RestoreProperty:_Restoring=1", "-Property:RestoreSources=elsewhere", "-Property:TargetFramework=net8.0"];
        string[] carried = ["-Property:IsGraphBuild=true", "-Property:_Row=1", "-Property:RestoreSources=elsewhere", "-Property:TargetFramework=net8.0"];
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];

        await tree.BindAsync();

        var restores = tree.Build.Started.Where(Restores).ToList();
        Assert.Single(restores);
        Assert.Equal(projects, tree.Build.RestoresOf.Order(StringComparer.Ordinal));
        Assert.All(restores, request => Assert.Equal(["-nologo", "-noAutoResponse", "-t:Restore", .. restored], request.Arguments.Skip(2).Take(restored.Length + 3)));
        Assert.All(restores, request =>
        {
            var (global, own) = (request.Arguments[^5], request.Arguments[^4]);
            Assert.Equal(["-Property:RestoreRecursive=false", "-RestoreProperty:RestoreRecursive=false", "-getProperty:MSBuildProjectFullPath"], request.Arguments.TakeLast(3));
            Assert.Equal(restored.Length + 10, request.Arguments.Count);
            Assert.StartsWith("-Property:RestoreSources=", global, StringComparison.Ordinal);
            Assert.NotEqual("-Property:RestoreSources=elsewhere", global);
            Assert.Equal($"-RestoreProperty:{global["-Property:".Length..]}", own);
        });
        Assert.All(tree.Build.Started.Where(Readies), request => Assert.Equal(["-Property:_Restoring=1", "-t:GenerateRestoreGraphFile"], MsbuildDouble.Given(request).Skip(6).Take(2)));
        Assert.All(
            tree.Build.Started.Where(request => MsbuildDouble.Verb(request) == "msbuild" && !Machines(request) && !Readies(request)),
            request => Assert.Equal(carried, MsbuildDouble.Given(request).Skip(6).Take(carried.Length)));
        // The restore and each run that writes its dependency graph (its readiness, above) take its own properties; no other.
        Assert.DoesNotContain(tree.Build.Started.Where(request => !Restores(request) && !Readies(request)), request => request.Arguments.Any(argument => argument.Contains("_Restoring", StringComparison.Ordinal)));
        Assert.Contains(tree.Build.Started, Compiles);
        Assert.Contains(tree.Build.Started, Preprocesses);
        Assert.All(tree.Build.Started.Where(request => Compiles(request) || Preprocesses(request)), request => Assert.Equal("-Property:TargetFramework=net10.0", MsbuildDouble.Given(request)[carried.Length + 7]));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A file a project's generators are given to read (an additional file) is what they write from: as it moves - outside
    /// the project's folder, where its build tool's answer does not - its generators write again, from the project's folder,
    /// and the build tool is asked nothing.
    /// </summary>
    [Fact]
    public async Task AnAdditionalFileThatMoved_RunsItsProjectsGeneratorsAgain_AskingTheBuildToolNothing()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain, packages: ["Shop.Generators"], additional: ["Shared/words.txt"]), Project("Other", Other)]);
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace App;\npublic static class Made { }\n"));
        tree.Put("Shared/words.txt", "one\n");
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put("Shared/words.txt", "two\n");
        await tree.BindAsync();

        Assert.Empty(Asked(tree, asked));
        Assert.Equal([temp.Combine("App")], tree.Build.Started.Skip(asked).Where(request => MsbuildDouble.Verb(request) == "exec").Select(request => request.WorkingDirectory));
    }

    /// <summary>
    /// Every generator a project's build references runs on its build's compilation - no text of a source deciding whether
    /// one runs, a project whose code names none run too - and decides itself what it writes by what the compiler binds: the
    /// SDK's regular-expression generator here writes the body of the method its attribute marks however C# lets the mark be
    /// written - by its name, through an alias another source declares (a global using), with a Unicode escape in its name -
    /// and that is what the project is bound with; it writes nothing where the code marks nothing, its name in a comment and
    /// a string alone. The mark binds as it would in a real build: the attribute's namespace is imported, as the SDK's
    /// implicit usings do not import it.
    /// </summary>
    [Theory]
    [InlineData("[GeneratedRegex(\"a+\")]", "")]
    [InlineData("[Gen(\"a+\")]", "global using Gen = System.Text.RegularExpressions.GeneratedRegexAttribute;\n")]
    [InlineData("[Generated\\u0052egex(\"a+\")]", "")]
    [InlineData("// [GeneratedRegex(\"a+\")]", "public static class Said { public const string Mark = \"[GeneratedRegex(\\\"a+\\\")]\"; }\n")]
    public async Task EveryGeneratorAProjectsBuildReferences_RunsAndDecidesWhatItWritesByWhatTheCompilerBinds_HoweverTheMarkIsWritten(string mark, string beside)
    {
        using var temp = new TempDirectory();
        var marked = !mark.StartsWith("//", StringComparison.Ordinal);
        var declared = marked ? "private static partial System.Text.RegularExpressions.Regex As();" : "private static System.Text.RegularExpressions.Regex As() => new(\"a+\");";
        using var tree = new Tree(temp, [Project("App", $"using System.Text.RegularExpressions;\n\nnamespace App;\npublic static partial class Use\n{{\n    {mark}\n    {declared}\n\n    public static bool Has(string text) => As().IsMatch(text);\n}}\n", shared: ["Shared/Beside.cs"]), Project("Other", Other)]);
        tree.Edit("Shared/Beside.cs", beside);

        var bound = await tree.BindAsync();
        var written = Directory.GetFiles(temp.Combine("resolved", "generated"), "*", SearchOption.AllDirectories).Where(file => file.EndsWith(".cs", StringComparison.Ordinal)).ToList();

        Assert.Equal([temp.Combine("App"), temp.Combine("Other")], tree.Build.Started.Where(request => MsbuildDouble.Verb(request) == "exec").Select(request => request.WorkingDirectory));
        Assert.DoesNotContain(bound["App/App.cs"].Extract.Dynamic, doubt => doubt.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Equal(["csharp:/App/App.Use.As()"], Targets(bound["App/App.cs"].Extract, "csharp:/App/App.Use.Has(string)", "As"));

        if (!marked)
        {
            Assert.Empty(written);
            return;
        }

        var made = Assert.Single(written);
        Assert.EndsWith(Path.Combine("System.Text.RegularExpressions.Generator", "System.Text.RegularExpressions.Generator.RegexGenerator", "RegexGenerator.g.cs"), made, StringComparison.Ordinal);
        Assert.Equal(
            "// <auto-generated/>\nnamespace App\n{\nstatic partial class Use\n{\n    private static partial global::System.Text.RegularExpressions.Regex As() => new global::System.Text.RegularExpressions.Regex(\"a+\");\n}\n}\n",
            File.ReadAllText(made));
    }

    /// <summary>
    /// A build a generator of whose run fails - a warning its compiler goes on past, ending well - is compiled without what
    /// they write, and each file of it says so at its first line, naming what the compiler said - the cause, never only the
    /// symptom at each use of what they would have written - and no file of another project does; its doubt kept, and the
    /// run asked again at the next sync.
    /// </summary>
    [Fact]
    public async Task ABuildWhoseGeneratorsFail_MarksEachOfItsFilesNamingWhatTheirRunSaid()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain, packages: ["Shop.Generators"]), Project("Other", Other)]);
        var app = temp.Combine("App", "App.csproj");
        const string Failed = "CSC : warning CS8785: Generator 'Made' failed to generate source. It will not contribute to the output and compilation errors may occur as a result.";
        var partly = new ExtractDynamic(1, $"its build for net10.0 is compiled without what its generators write: its compiler says a generator of it failed or was not run: {Failed}", CodeGraphResolverMarks.PartlyBound);
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace App;\npublic static class Made { }\n"));
        tree.Build.Answer(app, MsbuildStep.Generators, new ProcessResult(0, Failed + "\n", string.Empty, TimeSpan.Zero, TimedOut: false));

        var bound = await tree.BindAsync();

        Assert.Contains(partly, bound["App/App.cs"].Extract.Dynamic);
        Assert.DoesNotContain(bound["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.True(await tree.MovedAsync());

        var asked = tree.Build.Started.Count;
        var again = await tree.BindAsync();

        Assert.Equal([("msbuild", app), ("msbuild", app), ("exec", temp.Combine("App"))], Started(tree, asked));
        Assert.Contains(partly, again["App/App.cs"].Extract.Dynamic);
    }

    /// <summary>
    /// A build whose generators' run ran them and failed at errors of the build's own after - a name the compiler cannot
    /// bind - is no doubt of what they write: its file says the error where the code is, in the compiler's words, and nothing
    /// of its generators; nothing of it failed, and the next bind of a tree nothing moved in asks nothing and runs nothing.
    /// </summary>
    [Fact]
    public async Task ABuildWhoseRunFailsAtItsOwnErrors_AfterItsGenerators_IsNoDoubtOfThem_AndIsNotRunAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", "namespace App;\npublic static class Use { public static int Go() => Missing(); }\n"), Project("Other", Other)]);
        tree.Build.Answer(temp.Combine("App", "App.csproj"), MsbuildStep.Generators, new ProcessResult(1, "App.cs(2,52): error CS0103: The name 'Missing' does not exist in the current context\n", string.Empty, TimeSpan.Zero, TimedOut: false));

        var bound = await tree.BindAsync();

        Assert.DoesNotContain(bound["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Contains(bound["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.InError && mark.Why == "the compiler cannot bind 'Missing': CS0103: The name 'Missing' does not exist in the current context");
        Assert.False(await tree.MovedAsync());

        var asked = tree.Build.Started.Count;
        await tree.BindAsync();

        Assert.Empty(Started(tree, asked));
    }

    /// <summary>
    /// A build whose compiler stops before its generators - at an error of a source's syntax - is compiled without what they
    /// write, each file of it saying they did not run, with the compiler's errors; no failure, so the next bind of a tree
    /// nothing moved in asks nothing and runs nothing, and a move of the source runs them again.
    /// </summary>
    [Fact]
    public async Task ABuildWhoseCompilerStopsBeforeItsGenerators_SaysTheyDidNotRun_UntilWhatItReadsMoves()
    {
        using var temp = new TempDirectory();
        const string Said = "App.cs(2,55): error CS1002: ; expected";
        using var tree = new Tree(temp, [Project("App", "namespace App;\npublic static class Use { public static int Go() => 2 }\n"), Project("Other", Other)]);
        tree.Build.Answer(temp.Combine("App", "App.csproj"), MsbuildStep.Generators, new ProcessResult(1, Said + "\n", string.Empty, TimeSpan.Zero, TimedOut: false));

        var bound = await tree.BindAsync();

        Assert.Contains(
            new ExtractDynamic(1, $"its build for net10.0 is compiled without what its generators write: they did not run: its compiler stopped before them: {Said}", CodeGraphResolverMarks.PartlyBound),
            bound["App/App.cs"].Extract.Dynamic);
        Assert.False(await tree.MovedAsync());

        var asked = tree.Build.Started.Count;
        await tree.BindAsync();

        Assert.Empty(Started(tree, asked));

        tree.Edit("App/App.cs", Plain);
        await tree.BindAsync();

        Assert.Equal([("exec", temp.Combine("App"))], Started(tree, asked));
    }

    /// <summary>
    /// A project's generators run after each project of the tree it references, given the metadata of the graph's own
    /// compilation of each in place of its output, which no build made: the run fails on nothing and the project is bound
    /// whole, the regular-expression generator writing the body of the method its attribute marks with a constant the
    /// referenced project declares; nothing moved, nothing runs; a move of what the referenced project declares - the
    /// constant's value - runs the generators of both again, writing what it declares now; and a move of a body alone, which no
    /// metadata holds, runs the referenced project's alone.
    /// </summary>
    [Fact]
    public async Task AProjectsGenerators_AreGivenTheGraphsCompilationOfEachProjectItReferences_FollowingWhatItDeclares()
    {
        using var temp = new TempDirectory();
        const string patterns = "namespace Lib;\npublic static class Patterns\n{\n    public const string Word = \"a+\";\n\n    public static int Size() => 1;\n}\n";
        const string words = "namespace App;\npublic static partial class Use\n{\n    [System.Text.RegularExpressions.GeneratedRegex(Lib.Patterns.Word)]\n    private static partial System.Text.RegularExpressions.Regex As();\n\n    public static bool Has(string text) => As().IsMatch(text);\n}\n";
        using var tree = new Tree(temp, [Project("Lib", patterns), Project("App", words, references: ["Lib"])]);
        var lib = temp.Combine("Lib");
        var app = temp.Combine("App");

        var first = await tree.BindAsync();

        Assert.Equal([lib, app], Started(tree, 0).Where(start => start.Verb == "exec").Select(start => start.Of));
        Assert.DoesNotContain(first["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Equal(["csharp:/App/App.Use.As()"], Targets(first["App/App.cs"].Extract, "csharp:/App/App.Use.Has(string)", "As"));
        Assert.Contains("Regex(\"a+\")", Written(temp), StringComparison.Ordinal);
        Assert.False(await tree.MovedAsync());

        var asked = tree.Build.Started.Count;
        await tree.BindAsync();

        Assert.Empty(Started(tree, asked));

        tree.Edit("Lib/Lib.cs", patterns.Replace("\"a+\"", "\"b+\"", StringComparison.Ordinal));
        var declared = await tree.BindAsync();

        Assert.Equal([("exec", lib), ("exec", app)], Started(tree, asked));
        Assert.Contains("Regex(\"b+\")", Written(temp), StringComparison.Ordinal);
        Assert.DoesNotContain(declared["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        asked = tree.Build.Started.Count;
        tree.Edit("Lib/Lib.cs", patterns.Replace("\"a+\"", "\"b+\"", StringComparison.Ordinal).Replace("=> 1", "=> 2", StringComparison.Ordinal));
        await tree.BindAsync();

        Assert.Equal([("exec", lib)], Started(tree, asked));
        Assert.Contains("Regex(\"b+\")", Written(temp), StringComparison.Ordinal);
        Assert.False(await tree.MovedAsync());

        // What the regular-expression generator wrote of the tree, its one file.
        static string Written(TempDirectory temp)
            => File.ReadAllText(Assert.Single(Directory.GetFiles(temp.Combine("resolved", "generated"), "RegexGenerator.g.cs", SearchOption.AllDirectories)));
    }

    /// <summary>
    /// The metadata a project's generators are given of a project it references is emitted once, and kept over a change that
    /// leaves what it holds: a body's, again and again, by the process that made it and by one that begins after - and emitted
    /// anew as a declaration changes, in a folder of its own, the one before it gone. Red where a change of any source of the project emits it.
    /// </summary>
    [Fact]
    public async Task TheMetadataOfAProject_IsKeptOverAChangeOfABody_AndEmittedAgainAsADeclarationChanges()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib(1, "Size")), Project("App", "namespace App;\npublic static class Use { public static int Go() => 1; }\n", references: ["Lib"])]);
        var changed = new HashSet<string>(["Lib/Lib.cs"], StringComparer.Ordinal);
        await tree.BindAsync();
        var metadata = Assert.Single(Directory.GetFiles(temp.Combine("resolved", "generated"), "Lib.dll", SearchOption.AllDirectories));

        // What tells a file kept from one written again with the same bytes.
        byte[] mark = [1, 2, 3];
        File.WriteAllBytes(metadata, mark);

        tree.Edit("Lib/Lib.cs", Lib(2, "Size"));
        await tree.BindAsync(changed);
        Assert.Equal(mark, File.ReadAllBytes(metadata));

        tree.Restart();
        tree.Edit("Lib/Lib.cs", Lib(3, "Size"));
        await tree.BindAsync(changed);
        Assert.Equal(mark, File.ReadAllBytes(metadata));
        Assert.Empty(tree.Wholes);

        tree.Edit("Lib/Lib.cs", Lib(3, "Length"));
        await tree.BindAsync(changed);
        Assert.NotEqual(metadata, Assert.Single(Directory.GetFiles(temp.Combine("resolved", "generated"), "Lib.dll", SearchOption.AllDirectories)));

        static string Lib(int size, string name) => $"namespace Lib;\npublic static class Patterns {{ public static int {name}() => {size}; }}\n";
    }

    /// <summary>
    /// What a bind that stopped before it kept its records wrote of a project - its metadata of a declaration changed, and what
    /// its generators made - is never taken for what the records name: the change put back and another file's body changed, the
    /// generators of what references the project run on its metadata as it stands, what a generator writes is what it wrote of
    /// the tree as it stands, and what the stopped bind left is gone. So it is by the process that stopped and by one that
    /// begins after. Red where either is written over the one its record names.
    /// </summary>
    /// <param name="restarted">Whether a process that begins after binds the tree again.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatABindThatStoppedWroteOfAProject_IsNeverTakenForWhatItsRecordNames(bool restarted)
    {
        const string Ours = "namespace App;\npublic static class Made { }\n";
        const string Use = "namespace App;\npublic static class Use { public static int Go() => 1; }\n";
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib(1, "Size")), Project("App", Use, references: ["Lib"], packages: ["Shop.Generators"], additional: ["Shared/words.txt"])]);
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", Ours));
        tree.Put("Shared/words.txt", "one\n");
        await tree.BindAsync();
        var stood = File.ReadAllBytes(Metadata());

        tree.Files.StopsMaking = path => path == temp.Combine("resolved", "projects");
        tree.Edit("Lib/Lib.cs", Lib(1, "Length"));
        tree.Put("Shared/words.txt", "two\n");
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", Ours.Replace("{ }", "{ public const int Two = 2; }", StringComparison.Ordinal)));
        await Assert.ThrowsAsync<OperationCanceledException>(() => tree.BindAsync());

        // The premise: it wrote both, beside those the records name.
        Assert.NotEqual(stood, File.ReadAllBytes(Metadata()));
        Assert.Equal((2, 2), (Kept("Lib.dll").Length, Kept("Made.g.cs").Length));

        tree.Files.StopsMaking = null;
        tree.Edit("Lib/Lib.cs", Lib(2, "Size"));
        tree.Put("Shared/words.txt", "one\n");
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", Ours));

        if (restarted)
        {
            tree.Restart();
        }

        await tree.BindAsync();
        Assert.Equal(Ours, File.ReadAllText(Assert.Single(Kept("Made.g.cs"))));

        tree.Edit("App/App.cs", Use.Replace("=> 1", "=> 2", StringComparison.Ordinal));
        await tree.BindAsync();
        Assert.Equal(stood, File.ReadAllBytes(Metadata()));
        Assert.Equal(Metadata(), Assert.Single(Kept("Lib.dll")));
        Assert.Equal(Ours, File.ReadAllText(Assert.Single(Kept("Made.g.cs"))));

        string[] Kept(string name) => Directory.GetFiles(temp.Combine("resolved", "generated"), name, SearchOption.AllDirectories);

        // The metadata of Lib the last run of App's generators was given, as its command line names it.
        string Metadata()
        {
            var run = tree.Build.Started.Last(request => MsbuildDouble.Verb(request) == "exec" && request.WorkingDirectory == temp.Combine("App"));
            var line = Assert.Single(File.ReadAllLines(run.Arguments[^1].TrimStart('@')), line => line.Contains($"{Path.DirectorySeparatorChar}metadata{Path.DirectorySeparatorChar}", StringComparison.Ordinal));
            return line[(line.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim('"');
        }

        static string Lib(int size, string name) => $"namespace Lib;\npublic static class Patterns {{ public static int {name}() => {size}; }}\n";
    }

    /// <summary>
    /// A source a project's build names twice, spelled two ways, is compiled once, as its compiler does: the project binds as one
    /// that names it once - no declaration of it told as two - and so does what references it, whose generators are given its
    /// metadata. Red where each name is a source: its declarations are told twice, or the same tree is given to one compilation
    /// again, which fails the bind of every file.
    /// </summary>
    [Fact]
    public async Task ASourceABuildNamesTwice_IsCompiledOnce()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        var once = await tree.BindAsync();

        tree.Build.Amends(temp.Combine("Lib", "Lib.csproj"), arguments => [.. arguments, Path.Combine(temp.Combine("Lib"), "..", "Lib", "Lib.cs")]);
        tree.Put("Lib/notes.txt", "one\n");
        var twice = await tree.BindAsync();

        Assert.Equal(once.Keys.Order(StringComparer.Ordinal), twice.Keys.Order(StringComparer.Ordinal));
        Assert.All(twice, file => Assert.Equal(Json(once[file.Key].Extract), Json(file.Value.Extract)));
        Assert.DoesNotContain(twice["Lib/Lib.cs"].Extract.Dynamic, doubt => doubt.Kind == CodeGraphResolverMarks.InError);

        static string Json(FileExtract extract) => System.Text.Json.JsonSerializer.Serialize(extract, JsonStateFile.LineOptions);
    }

    /// <summary>
    /// A bind whose answer no manifest or view came to hold - its sync stopped once the index was written - leaves an index that
    /// names the bindings it answered, so a sync told that no file changed since the tree it follows does not take it for that
    /// tree's: it binds again what an assembly outside the tree moved. Red where the index names the files alone.
    /// </summary>
    /// <param name="restarted">Whether a process that begins after binds the tree again.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABindWhoseAnswerWasNotHeld_IsNotTakenForTheTreesOwn_ThoughNoFileChanged(bool restarted)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", "namespace Api { public static class Thing { public static int Make() => 1; } }\n"));
        using var tree = new Tree(temp, [Project("App", "namespace App;\npublic static class Use { public static int Go() => Api.Thing.Make(); }\n", assemblies: [api])]);
        var first = await tree.BindAsync();
        Assert.DoesNotContain(first["App/App.cs"].Extract.Dynamic, doubt => doubt.Kind == CodeGraphResolverMarks.InError);

        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", "namespace Api { public static class Other { } }\n"));
        var lost = await tree.BindElsewhereAsync();
        Assert.Contains(lost["App/App.cs"].Extract.Dynamic, doubt => doubt.Kind == CodeGraphResolverMarks.InError);

        if (restarted)
        {
            tree.Restart();
        }

        var bound = await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal));

        Assert.Equal(lost["App/App.cs"].Tag, bound["App/App.cs"].Tag);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A version of a project's file - a side of a change - is bound with the files of each project that references it only where
    /// what they compile against is another there: a member whose code alone is another binds that project's files alone; one
    /// put in that hides a base's binds the call of an untouched file of a project after it to what its compiler binds it to
    /// there - and a project after that one, which is shown nothing another, as the tree does. Nothing is asked of the build tool.
    /// So is one whose changed project another SDK's compiler compiles. Red where every project after a changed one is bound
    /// again, or where that compiler is given the tree's text.
    /// </summary>
    /// <param name="elsewhere">Whether the changed project's build runs another SDK than the tree's.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AVersionOfAProjectsFile_IsBoundWithTheProjectsThatCompileAgainstWhatItMakesAnother_UntouchedFilesAmongThem(bool elsewhere)
    {
        using var temp = new TempDirectory();
        const string lib = "namespace Lib;\npublic class Base\n{\n    public int Size() => 1;\n}\npublic class Child : Base\n{\n}\n";
        using var tree = new Tree(temp,
        [
            Project("Lib", lib),
            Project("App", "namespace App;\npublic static class User\n{\n    public static int Use(Lib.Child child) => child.Size();\n}\n", references: ["Lib"]),
            Project("Top", "namespace Top;\npublic static class Last\n{\n    public static int Go() => App.User.Use(null!);\n}\n", references: ["App"]),
        ], compilers: elsewhere);

        if (elsewhere)
        {
            tree.Build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        }

        var first = await tree.BindAsync();
        Assert.Equal(["csharp:/Lib/Lib.Base.Size()"], Targets(first["App/App.cs"].Extract, "csharp:/App/App.User.Use(Lib.Child)", "Size"));

        // The one after it is in error, for its build is given no Lib, whose type the member it calls takes: nothing Lib declares mends that.
        Assert.Contains(first["Top/Top.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.InError);
        var asked = tree.Build.Started.Count;

        var body = await tree.VersionAsync(("Lib/Lib.cs", lib.Replace("=> 1", "=> 2", StringComparison.Ordinal)));
        Assert.Equal(["Lib/Lib.cs"], body.Keys.Order(StringComparer.Ordinal));

        var hidden = await tree.VersionAsync(("Lib/Lib.cs", lib.Replace("Child : Base\n{\n", "Child : Base\n{\n    public new int Size() => 5;\n", StringComparison.Ordinal)));

        // What another SDK's compiler read of the names no compilation here follows: every file that may see one is bound.
        Assert.Equal(elsewhere ? ["App/App.cs", "Lib/Lib.cs", "Top/Top.cs"] : ["App/App.cs", "Lib/Lib.cs"], hidden.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["csharp:/Lib/Lib.Child.Size()"], Targets(hidden["App/App.cs"], "csharp:/App/App.User.Use(Lib.Child)", "Size"));

        Assert.Equal(asked, tree.Build.Started.Count);
    }

    /// <summary>
    /// A version of one file of a project asks the graph for the extracts of the files its code names something of, and of no other its project compiles: each
    /// is known bound by its tag alone. Red where every file of the project is read to know it is bound.
    /// </summary>
    [Fact]
    public async Task AVersionOfOneFile_AsksOnlyForTheExtractsOfTheFilesItNames()
    {
        using var temp = new TempDirectory();
        const string lib = "namespace Lib;\npublic static class Step\n{\n    public static int Go() => Named.One() + 1;\n}\n";
        string[] apart = [.. Enumerable.Range(0, 5).Select(at => $"Lib/Apart{at}.cs")];
        using var tree = new Tree(temp, [Project("Lib", lib, shared: ["Lib/Named.cs", .. apart])]);

        tree.Edit("Lib/Named.cs", "namespace Lib;\npublic static class Named\n{\n    public static int One() => 1;\n}\n");

        for (var at = 0; at < apart.Length; at++)
        {
            tree.Edit(apart[at], $"namespace Lib;\npublic static class Apart{at}\n{{\n    public static int One() => 1;\n}}\n");
        }

        Assert.Equal(["Lib/Lib.cs", "Lib/Named.cs", .. apart], (await tree.BindAsync()).Keys.Where(path => path.EndsWith(".cs", StringComparison.Ordinal)).OrderBy(path => path.Contains("Apart", StringComparison.Ordinal)).ThenBy(path => path, StringComparer.Ordinal));

        var version = await tree.VersionAsync(("Lib/Lib.cs", lib.Replace("+ 1", "+ 2", StringComparison.Ordinal)));

        Assert.Equal(["Lib/Lib.cs"], version.Keys);
        Assert.Equal(["csharp:/Lib/Lib.Named.One()"], Targets(version["Lib/Lib.cs"], "csharp:/Lib/Lib.Step.Go()", "One"));

        // The project's own, which says what builds it, is no file it compiles.
        Assert.Equal(["Lib/Named.cs"], tree.HeldAsked.Where(path => path.EndsWith(".cs", StringComparison.Ordinal)).Distinct(StringComparer.Ordinal));
    }

    /// <summary>
    /// A version whose file shows another thing than the tree's reads the last binding of the files that may be bound to it, and of no other its projects compile, where what is kept beside
    /// the extracts says which those are (<see cref="CodeGraphVersion.Saying"/>); where nothing does, of every file. It binds the same files either way: one that writes no name of what moved among them, bound to it
    /// by a loop. Red where each file is read to know that it is not.
    /// </summary>
    [Fact]
    public async Task AVersionThatShowsAnotherThing_ReadsOnlyTheFilesThatMayBeBoundToIt()
    {
        using var temp = new TempDirectory();
        const string lib = "namespace Lib;\npublic class Rows\n{\n    public System.Collections.Generic.List<int>.Enumerator GetEnumerator() => default;\n}\n";
        string[] apart = [.. Enumerable.Range(0, 5).Select(at => $"Lib/Apart{at}.cs")];
        using var tree = new Tree(temp, [Project("Lib", lib, shared: ["Lib/Has.cs", "Lib/Loops.cs", .. apart])]);

        tree.Edit("Lib/Has.cs", "namespace Lib;\npublic static class Has\n{\n    public static Rows All() => null!;\n}\n");
        tree.Edit("Lib/Loops.cs", "namespace Lib;\npublic static class Loops\n{\n    public static void Go() { foreach (var one in Has.All()) { } }\n}\n");

        for (var at = 0; at < apart.Length; at++)
        {
            tree.Edit(apart[at], $"namespace Lib;\npublic static class Apart{at}\n{{\n    public static int One() => 1;\n}}\n");
        }

        await tree.BindAsync();
        var newer = lib.Replace("<int>", "<long>", StringComparison.Ordinal);
        var every = await tree.VersionAsync(("Lib/Lib.cs", newer));

        Assert.Contains("Lib/Loops.cs", every.Keys);
        Assert.DoesNotContain(apart[0], every.Keys);
        Assert.Subset(tree.HeldAsked.ToHashSet(StringComparer.Ordinal), apart.ToHashSet(StringComparer.Ordinal));

        tree.HeldAsked.Clear();
        tree.Saying = tree.HeldSaying;
        var some = await tree.VersionAsync(("Lib/Lib.cs", newer));

        Assert.Equal(every.Keys.Order(StringComparer.Ordinal), some.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(tree.HeldAsked.Intersect(apart, StringComparer.Ordinal));
    }

    /// <summary>
    /// A project's generators are given nothing of what its compilation is made without - a project it references that is
    /// not compiled, an assembly its compiler command line names that is not there - as its build's compiler would refuse
    /// either: their run fails on neither, and what they wrote may not be what its build's generators write, so the project's
    /// file is partly bound, saying at its first line each they ran without and why, a change of the project among them
    /// meeting it; its code that binds nothing there says why, met by the same change; and the next bind asks again the
    /// project not compiled alone, as a project first asked is - its unread record names no listing to keep - running no
    /// generator. The build tool leaves a hint path that is not there unresolved, so the
    /// command line names the assembly that is not there by the row's amending it.
    /// </summary>
    [Fact]
    public async Task AProjectsGenerators_AreGivenNothingOfWhatItsCompilationIsMadeWithout_AndItsFilesArePartlyBoundSayingEach()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        var gone = outside.Combine("Gone.dll");
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", Making));
        using var tree = new Tree(temp, [Project("Lib", Lib, assemblies: [api]), Project("App", App, references: ["Lib"])]);
        tree.Build.Amends(temp.Combine("App", "App.csproj"), line => [$"/reference:{gone}", .. line]);
        tree.Files.Unreadable.Add(api);
        var lib = temp.Combine("Lib", "Lib.csproj");
        var unread = $"it is not compiled: its reference '{api}' cannot be read: it is held by another process";

        var bound = await tree.BindAsync();

        Assert.Contains(
            new ExtractDynamic(1, $"its build for net10.0 is compiled without what its generators write: they ran without the assembly '{gone}' it references: it is not there; they ran without the project 'Lib/Lib.csproj' it references: {unread}", CodeGraphResolverMarks.PartlyBound),
            bound["App/App.cs"].Extract.Dynamic);
        Assert.Contains(
            bound["App/App.cs"].Extract.Dynamic,
            mark => mark.Kind == CodeGraphResolverMarks.InError
                && mark.Why.Contains($"the project 'Lib/Lib.csproj' it references: {unread}", StringComparison.Ordinal));

        var asked = tree.Build.Started.Count;
        await tree.BindAsync();

        // Lib's record, unread, names no build whose listing of item types is kept, so it is asked as a project first asked
        // is: its readiness, its listing - the preprocessed project and the properties it writes - and its design-time build.
        Assert.Equal([("msbuild", lib), ("msbuild", lib), ("msbuild", lib), ("msbuild", lib)], Started(tree, asked));
    }

    /// <summary>
    /// A project whose build signs its assembly is given to the generators of the one that references it as any other is - its
    /// key read as the compiler reads it - so they run without nothing, and no file of either is marked.
    /// </summary>
    [Fact]
    public async Task AProjectsGenerators_AreGivenASignedProjectItReferences()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        tree.Build.Amends(temp.Combine("Lib", "Lib.csproj"), arguments => [.. arguments, "/keyfile:signing.snk"]);
        File.WriteAllBytes(temp.Combine("Lib", "signing.snk"), CSharpTrees.StrongNameKey());

        var bound = await tree.BindAsync();

        Assert.Contains(temp.Combine("App"), Started(tree, 0).Where(start => start.Verb == "exec").Select(start => start.Of));
        Assert.Empty(bound["Lib/Lib.cs"].Extract.Dynamic);
        Assert.Empty(bound["App/App.cs"].Extract.Dynamic);
    }

    /// <summary>
    /// A project's build planned whose compilation fails after - a source of it taken away once it is planned, while the
    /// generators of another project compiled before the one that references it run - is what the generators of that one run
    /// without too: given nothing of it, as its output is not there, and its file partly bound saying the project and why its
    /// compilation is none, a change of the project meeting it.
    /// </summary>
    [Fact]
    public async Task AReferencedBuildPlannedWhoseCompilationFailsAfter_IsWhatAProjectsGeneratorsRanWithout_SaidAndMetByItsChange()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("Mid", Other), Project("App", App, references: ["Lib", "Mid"])]);
        var source = temp.Combine("Lib", "Lib.cs");
        tree.Build.RemovesWhileGenerating(temp.Combine("Mid", "Mid.csproj"), source);

        var bound = await tree.BindAsync();

        Assert.Equal([temp.Combine("Lib"), temp.Combine("Mid"), temp.Combine("App")], Started(tree, 0).Where(start => start.Verb == "exec").Select(start => start.Of));
        Assert.Contains(
            new ExtractDynamic(1, "its build for net10.0 is compiled without what its generators write: they ran without the project 'Lib/Lib.csproj' it references: its build for net10.0 is not compiled: its source 'Lib/Lib.cs' is not there", CodeGraphResolverMarks.PartlyBound),
            bound["App/App.cs"].Extract.Dynamic);
    }

    /// <summary>
    /// A project whose compilation fails once it is planned - a source of it taken away while another's generators run -
    /// says its own code is read of no file, so the file the graph keeps out that it would compile stays in doubt by the names
    /// it says; it says why on itself, its build's own why, and its file no build read is bound to nothing with that why,
    /// tagged by it, so the file is bound again as the project compiles again, whether or not its blob moved - whichever SDK's
    /// compiler compiles it, which says so. Red where the file is named as one whose every reach is told, while nothing is,
    /// where the project says nothing of why, or where the file is left to the contract's word that its resolver gave no
    /// binding of it - as where a project another SDK's compiler compiles is taken for compiled because its plan said so.
    /// </summary>
    /// <param name="otherSdk">Whether the project's build runs another SDK's compiler than the tree's.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AProjectPlannedWhoseCompilationFailsAfter_NamesNoFileItsOwnCodeIsReadOf(bool otherSdk)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("Mid", Other), Project("App", App, references: ["Lib", "Mid"])], compilers: otherSdk);
        tree.Generated("Lib/Made.g.cs", "// <auto-generated/>\nnamespace Lib;\npublic static class Made { public static int Run() => Thing.Make(); }\n");
        var source = temp.Combine("Lib", "Lib.cs");
        tree.Build.RemovesWhileGenerating(temp.Combine("Mid", "Mid.csproj"), source);

        if (otherSdk)
        {
            tree.Build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        }

        var bound = await tree.BindAsync();

        Assert.Equal([new ExtractDynamic(1, $"its project 'Lib/Lib.csproj' is not compiled: its source '{PathContainment.Forward(Path.GetRelativePath(temp.Path, source))}' is not there", CodeGraphResolverMarks.Unbound)], bound["Lib/Lib.cs"].Extract.Dynamic);
        Assert.Empty(tree.BuiltOf("Lib/Lib.csproj")!.Reaches);
        Assert.Empty(tree.BuiltOf("Lib/Lib.csproj")!.Files);
        Assert.Equal([new ExtractDynamic(1, $"its build for net10.0 is not compiled: its source '{PathContainment.Forward(Path.GetRelativePath(temp.Path, source))}' is not there", CodeGraphResolverMarks.PartlyBound)], tree.BuiltOf("Lib/Lib.csproj")!.Dynamic);
    }

    /// <summary>
    /// A file no build read as its project's compilation failed once it was planned - its source taken away meanwhile - is
    /// bound again by the next sync once the source is back as it was, though its blob and every key the project is bound by
    /// stand: its tag is of why it was bound to nothing, never of the key. Red where such a file is tagged by its key, so the
    /// next sync keeps it bound to nothing.
    /// </summary>
    [Fact]
    public async Task AFileNoBuildReadAsItsCompilationFailedAfter_IsBoundAgainOnceItsSourceIsBack_ThoughItsBlobDidNotMove()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("Mid", Other), Project("App", App, references: ["Lib", "Mid"])]);
        var source = temp.Combine("Lib", "Lib.cs");
        tree.Build.RemovesWhileGenerating(temp.Combine("Mid", "Mid.csproj"), source);
        Assert.Contains(CodeGraphResolverMarks.Unbound, (await tree.BindAsync())["Lib/Lib.cs"].Extract.Dynamic.Select(mark => mark.Kind));

        tree.Build.KeepsWhileGenerating(temp.Combine("Mid", "Mid.csproj"));
        File.WriteAllText(source, Lib);
        var bound = await tree.BindAsync();

        Assert.Empty(bound["Lib/Lib.cs"].Extract.Dynamic);
        Assert.Null(tree.BuiltOf("Lib/Lib.csproj")!.Dynamic);
    }

    /// <summary>
    /// A build making items of a type whose name its build tool does not tell - a task's <c>Output</c> naming it through a
    /// property function - leaves the files those items name watched by none: each file of its project says so at its first
    /// line, naming the name and why, and no file of another project does; the name is part of the project's key, so as its
    /// import comes to name the type plainly the project is bound again, the mark gone, never kept from the bind before.
    /// </summary>
    [Fact]
    public async Task AnItemTypeItsBuildToolTellsNoNameOf_MarksEachFileOfItsProjectNamingIt_UntilItIsTold()
    {
        static string Targets(string name) => $"<Project>\n  <Target Name=\"Ship\">\n    <CreateItem Include=\"../Data/shipped.json\">\n      <Output TaskParameter=\"Include\" ItemName=\"{name}\" />\n    </CreateItem>\n  </Target>\n</Project>\n";

        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["../Build/Ship.targets"] }.Text);
        tree.Put("Build/Ship.targets", Targets("$([System.String]::Copy('Shipped'))"));
        tree.Put("Data/shipped.json", "{}\n");

        var first = await tree.BindAsync();

        Assert.Equal(
            [new ExtractDynamic(1, "its build for net10.0 makes items of a type its build tool tells no name of - '$([System.String]::Copy('Shipped'))': it calls a property function, whose value the build tool's answer does not give - so no file they name is watched", CodeGraphResolverMarks.PartlyBound)],
            first["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Put("Build/Ship.targets", Targets("Shipped"));
        var told = await tree.BindAsync();

        Assert.NotSame(first["App/App.cs"].Extract, told["App/App.cs"].Extract);
        Assert.DoesNotContain(told["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Same(first["Other/Other.cs"].Extract, told["Other/Other.cs"].Extract);
    }

    /// <summary>
    /// A file a project's evaluation imports where it is there by any name - its <c>.user</c> file, which the SDK imports -
    /// coming where none was lists the project's item types again, though it is neither props nor targets nor moves an
    /// import named before: the path its evaluation looked at is part of what keeps the listing. A type it declares is
    /// asked, so the file its item names outside the project's folder is watched, and its edit asks the project again.
    /// </summary>
    [Fact]
    public async Task AUserFileComingBesideAProject_ListsItsItemTypesAgain_SoWhatItsItemsNameIsWatched()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("Data/shipped.json", "{}\n");
        await tree.BindAsync();

        tree.Put("App/App.csproj.user", "<Project>\n  <ItemGroup>\n    <Shipped Include=\"../Data/shipped.json\" />\n  </ItemGroup>\n</Project>\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Put("Data/shipped.json", "{\"rows\":1}\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], tree.Build.Started.Where(Compiles).Select(request => MsbuildDouble.Given(request)[1]));
    }

    /// <summary>
    /// A path a project's property pass looks at made of a property - an <c>Exists</c> of a property group's condition, of a
    /// property's value, of an import's - is watched as the property held where the pass looks, as the copy of that pass
    /// tells it, never as the build's answer gives it: defined again after the look, or set again by a target of the build,
    /// which runs after the evaluation. The marker file coming where the evaluation looked lists the project's item types
    /// again, though it is no import and moves no import named before; then nothing is asked until something moves.
    /// </summary>
    [Theory]
    [InlineData("""<PropertyGroup Condition="Exists('$(Marker)')"><UseCodegen>true</UseCodegen></PropertyGroup><PropertyGroup><Marker>$(MSBuildThisFileDirectory)other.flag</Marker></PropertyGroup><Import Project="codegen.targets" Condition="'$(UseCodegen)' == 'true'" />""")]
    [InlineData("""<PropertyGroup><UseCodegen>$([System.IO.File]::Exists('$(Marker)'))</UseCodegen></PropertyGroup><PropertyGroup><Marker>$(MSBuildThisFileDirectory)other.flag</Marker></PropertyGroup>""")]
    [InlineData("""<Import Project="codegen.targets" Condition="Exists('$(Marker)')" /><PropertyGroup><Marker>$(MSBuildThisFileDirectory)other.flag</Marker></PropertyGroup>""")]
    [InlineData("""<PropertyGroup Condition="Exists('$(Marker)')"><UseCodegen>true</UseCodegen></PropertyGroup><Target Name="Remark" BeforeTargets="CoreCompile"><PropertyGroup><Marker>$(MSBuildThisFileDirectory)other.flag</Marker></PropertyGroup></Target>""")]
    public async Task APathThePropertyPassLooksAt_IsWatchedAsThePropertyHeldWhereItLooks_NeverAsTheAnswerGivesIt(string after)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var app = temp.Combine("App", "App.csproj");
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["codegen.props"] }.Text);
        tree.Put("App/codegen.props", $"<Project>\n  <PropertyGroup><Marker>$(MSBuildThisFileDirectory)use-codegen.flag</Marker></PropertyGroup>\n  {after}\n</Project>\n");
        tree.Put("App/codegen.targets", "<Project />\n");
        await tree.BindAsync();

        tree.Put("App/use-codegen.flag", "on\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([app], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A file a project imports that declares MSBuild's namespace - a package's props as NuGet writes them, which the
    /// preprocessor inlines each element of declaring it - whose property pass makes a probe leaves the project's listing kept:
    /// the copy of that pass declares a namespace on no element but the project's, as the build tool refuses one anywhere
    /// else (<c>MSB4066</c>), so it answers, no file is marked, and the next sync finds nothing moved and asks nothing.
    /// </summary>
    [Fact]
    public async Task AnImportThatDeclaresMSBuildsNamespace_LeavesItsProjectsListingKept()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["codegen.props"] }.Text);
        tree.Put("App/codegen.props", "<Project xmlns=\"http://schemas.microsoft.com/developer/msbuild/2003\">\n  <PropertyGroup><Marker>$(MSBuildThisFileDirectory)use-codegen.flag</Marker></PropertyGroup>\n  <PropertyGroup Condition=\"Exists('$(Marker)')\"><UseCodegen>true</UseCodegen></PropertyGroup>\n  <PropertyGroup><Marker>$(MSBuildThisFileDirectory)other.flag</Marker></PropertyGroup>\n</Project>\n");
        var bound = await tree.BindAsync();

        Assert.Contains(tree.Build.Passed, passed => passed.Text.Contains(CSharpPropertyPass.At, StringComparison.Ordinal));
        Assert.DoesNotContain(bound["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Build.Started.Clear();

        Assert.False(await tree.MovedAsync());

        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A path a <c>Remove</c> after a list's <c>Exists</c> names is made of what the property pass left of the property it
    /// reads, as the copy of that pass tells it, never of what a target of the build sets after: the file it names coming
    /// there, above the tree's root, asks that project's build tool again, and no other project's.
    /// </summary>
    [Fact]
    public async Task APathARemoveAfterAListsExistsNames_IsMadeOfWhatThePropertyPassLeft_NeverOfWhatATargetSetsAfter()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)], root: "repo");
        File.WriteAllText(temp.Combine("Outer.props"), "<Project>\n  <PropertyGroup>\n    <OuterGone>../../Gone.cfg</OuterGone>\n  </PropertyGroup>\n  <ItemGroup>\n    <PotentialOuter Include=\"$(MSBuildThisFileDirectory)Outer.cfg\" />\n    <OuterFiles Include=\"x\" Condition=\"'@(PotentialOuter->Exists())' != ''\" />\n    <PotentialOuter Remove=\"$(OuterGone)\" />\n  </ItemGroup>\n  <Target Name=\"Regone\" BeforeTargets=\"CoreCompile\">\n    <PropertyGroup>\n      <OuterGone>../../Other.cfg</OuterGone>\n    </PropertyGroup>\n  </Target>\n</Project>\n");
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["../../Outer.props"] }.Text);
        await tree.BindAsync();

        File.WriteAllText(temp.Combine("Gone.cfg"), "root = true\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("repo", "App", "App.csproj")], tree.Build.Started.Where(Compiles).Select(request => MsbuildDouble.Given(request)[1]));
    }

    /// <summary>
    /// A file a project's evaluation looks for in each folder above its own - an <c>Above</c> function's name - coming above
    /// the tree's root, where no listing of the tree sees it, asks that project again and lists its item types again, and
    /// no other project; then nothing is asked until something moves.
    /// </summary>
    [Fact]
    public async Task AFileAProjectLooksForAboveTheTreesRoot_ComingThere_AsksThatProjectAgainAndListsItsItemTypesAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)], root: "repo");
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false }.Text.Replace("  </PropertyGroup>\n", "    <Outer>$([MSBuild]::GetDirectoryNameOfFileAbove($(MSBuildProjectDirectory), 'Outer.props'))</Outer>\n  </PropertyGroup>\n  <Import Project=\"$(Outer)/Outer.props\" Condition=\"Exists('$(Outer)/Outer.props')\" />\n", StringComparison.Ordinal));
        await tree.BindAsync();

        File.WriteAllText(temp.Combine("Outer.props"), "<Project />\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        var app = temp.Combine("repo", "App", "App.csproj");
        Assert.Equal([app], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));
        Assert.Equal([app], tree.Build.Started.Where(Compiles).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A path a list's <c>Exists</c> asks of its items - the editorconfig discovery's shape: a list a file outside the tree
    /// declares, naming a file above the tree's root, where no listing of the tree sees it, and a path a Remove of it after
    /// names by a property - coming there asks that project's build tool again, and no other project's, without listing its
    /// item types again: its answer, not its listing, looked there. Then nothing is asked until something moves.
    /// </summary>
    [Fact]
    public async Task APathAListsExistsAsksOfItsItems_ComingAboveTheTreesRoot_AsksThatProjectAgainWithoutListingItAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)], root: "repo");
        File.WriteAllText(temp.Combine("Outer.props"), "<Project>\n  <PropertyGroup>\n    <OuterGone>../../Gone.cfg</OuterGone>\n  </PropertyGroup>\n  <ItemGroup>\n    <PotentialOuter Include=\"$(MSBuildThisFileDirectory)Outer.cfg\" />\n    <OuterFiles Include=\"x\" Condition=\"'@(PotentialOuter->Exists())' != ''\" />\n    <PotentialOuter Remove=\"$(OuterGone)\" />\n  </ItemGroup>\n</Project>\n");
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["../../Outer.props"] }.Text);
        await tree.BindAsync();

        File.WriteAllText(temp.Combine("Outer.cfg"), "root = true\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        var app = temp.Combine("repo", "App", "App.csproj");
        Assert.DoesNotContain(tree.Build.Started, Preprocesses);
        Assert.Equal([app], tree.Build.Started.Where(Compiles).Select(request => MsbuildDouble.Given(request)[1]));

        File.WriteAllText(temp.Combine("Gone.cfg"), "root = true\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);
        Assert.Equal([app], tree.Build.Started.Where(Compiles).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);
    }

    /// <summary>
    /// A time of what is at an item's path its evaluation reads outside a target - a modifier called of a list - is no state its
    /// answer can be kept by: each file of the project says so at its first line, naming the call and why, no file of another
    /// project does, and the project is asked again at each sync, the other not.
    /// </summary>
    [Fact]
    public async Task ATimeOfAnItemsPathItsEvaluationReads_MarksEachFileOfItsProject_AndAsksItAgainEachSync()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false }.Text.Replace("</Project>\n", "  <ItemGroup>\n    <Stamped Include=\"x\" Condition=\"'@(Compile->ModifiedTime())' != ''\" />\n  </ItemGroup>\n</Project>\n", StringComparison.Ordinal));

        var first = await tree.BindAsync();

        Assert.Equal(
            [new ExtractDynamic(1, "its build for net10.0 depends on what is at a path the tool cannot watch - its evaluation reads '->ModifiedTime()' of the items of 'Compile', a time of what is at a path, which no state of a path the tool keeps tells - so what comes or goes there is not watched", CodeGraphResolverMarks.PartlyBound)],
            first["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], tree.Build.Started.Where(Compiles).Select(request => MsbuildDouble.Given(request)[1]));
    }

    /// <summary>
    /// A path a project's evaluation looks at that is made by a property function, whose value no design-time build's answer
    /// gives, is no path the tool can watch: each file of the project says so at its first line, naming the path and why,
    /// and no file of another project does; its listing is never kept, so never cached: the project is asked again at the
    /// next sync, though nothing moved, and its item types listed again, the other's not.
    /// </summary>
    [Fact]
    public async Task APathAProjectLooksAtThroughAPropertyFunction_MarksEachFileOfIt_AndItsItemTypesAreListedEachTimeItIsAsked()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false }.Text.Replace("</Project>\n", "  <Import Project=\"$([MSBuild]::NormalizePath($(MSBuildProjectDirectory), 'x.props'))\" Condition=\"Exists('$([MSBuild]::NormalizePath($(MSBuildProjectDirectory), 'x.props'))')\" />\n</Project>\n", StringComparison.Ordinal));

        var first = await tree.BindAsync();

        Assert.Equal(
            [new ExtractDynamic(1, "its build for net10.0 depends on what is at a path the tool cannot watch - its evaluation looks at '$([MSBuild]::NormalizePath($(MSBuildProjectDirectory), 'x.props'))': it is made by a property function, whose value the build tool's answer does not give - so what comes or goes there is not watched", CodeGraphResolverMarks.PartlyBound)],
            first["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));
    }

    /// <summary>
    /// What the SDK's evaluation looks at that no path the tool can watch is made of - an import of a file of the build tool's
    /// own folder, which a property function names, and one an SDK resolver finds, as the SDK writes them - is the toolset's,
    /// which its key covers - what the machine answers there asked of the build tool: no file is marked and the listing is
    /// kept, so a file coming that moves nothing it read lists nothing. The same reading a property the project sets, or one
    /// the SDK makes of such, the tree can change: each file of that project says so at its first line, and no file of
    /// another project does.
    /// </summary>
    [Fact]
    public async Task WhatTheSdkLooksAtThatNoPathMakes_MarksNoFileAndKeepsItsListing_ButReadingAPropertyTheProjectSetsMarksIt()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.Machine["$([MSBuild]::GetToolsDirectory32())"] = temp.Combine("tools");
        tree.Build.Machine["$([MSBuild]::IsOSPlatform('windows'))"] = "True";
        tree.Build.SdkTargetsMore = """
              <Import Project="$([MSBuild]::GetToolsDirectory32())\..\Microsoft.DesignTime.targets" Condition="'$(MSBuildRuntimeType)' == 'Full' and exists('$([MSBuild]::GetToolsDirectory32())\..\Microsoft.DesignTime.targets')" />
              <Import Project="Sdk.props" Sdk="Microsoft.iOS.Windows.Sdk.Aliased.net10.0_26.0" Condition=" $([MSBuild]::IsOSPlatform('windows'))" />
              <Import Project="$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(SharedProps)))" Condition="Exists('$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(SharedProps)))')" />
              <PropertyGroup>
                <_X>$(TreeProp)</_X>
              </PropertyGroup>
              <Import Project="$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(_X)))" Condition="Exists('$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(_X)))')" />

            """;

        var first = await tree.BindAsync();

        Assert.DoesNotContain(first["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Put("App/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], tree.Build.Started.Where(Compiles).Select(request => MsbuildDouble.Given(request)[1]));
        Assert.DoesNotContain(tree.Build.Started, Preprocesses);

        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false }.Text.Replace("  </PropertyGroup>\n", "    <SharedProps>../shared.props</SharedProps>\n  </PropertyGroup>\n", StringComparison.Ordinal));
        var set = await tree.BindAsync();

        Assert.Equal(
            [new ExtractDynamic(1, "its build for net10.0 depends on what is at a path the tool cannot watch - its evaluation looks at '$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(SharedProps)))': it is made by a property function, whose value the build tool's answer does not give - so what comes or goes there is not watched", CodeGraphResolverMarks.PartlyBound)],
            set["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.DoesNotContain(set["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Put("Other/Other.csproj", new MsbuildProject { BuildWrites = false }.Text.Replace("  </PropertyGroup>\n", "    <TreeProp>../shared.props</TreeProp>\n  </PropertyGroup>\n", StringComparison.Ordinal));
        var made = await tree.BindAsync();

        Assert.Equal(
            [new ExtractDynamic(1, "its build for net10.0 depends on what is at a path the tool cannot watch - its evaluation looks at '$([MSBuild]::NormalizePath($(MSBuildThisFileDirectory), $(_X)))': it is made by a property function, whose value the build tool's answer does not give - so what comes or goes there is not watched", CodeGraphResolverMarks.PartlyBound)],
            made["Other/Other.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
    }

    /// <summary>
    /// What the SDK's evaluation looks at that no path the tool can watch is made of, built on an environment variable whose
    /// value points below the tree's root, is the tree's - whatever set it: each file of each project says so at its first
    /// line.
    /// </summary>
    [Fact]
    public async Task WhatTheSdkLooksAtThroughAnEnvironmentVariablePointingIntoTheTree_IsTheTrees()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var name = $"DssHarnessGraphRow{Guid.NewGuid():N}";
        tree.Build.SdkTargetsMore = Looking(name);
        var why = $"its build for net10.0 depends on what is at a path the tool cannot watch - its evaluation looks at '$([MSBuild]::NormalizePath($({name}), 'x.props'))': it is made by a property function, whose value the build tool's answer does not give - so what comes or goes there is not watched";

        tree.Build.Variables[name] = temp.Combine("build");
        var bound = await tree.BindAsync();

        Assert.Equal([new ExtractDynamic(1, why, CodeGraphResolverMarks.PartlyBound)], bound["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.Equal([new ExtractDynamic(1, why, CodeGraphResolverMarks.PartlyBound)], bound["Other/Other.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
    }

    /// <summary>
    /// What the SDK's evaluation looks at that no path the tool can watch is made of, built on an environment variable whose
    /// value points outside the tree, is the toolset's, and the listing its value keys: no file is marked, a sync where it
    /// stands lists nothing again, and a change of it lists every project's item types again - but of a secret-shaped one,
    /// which the build tool is started without and whose value is never kept.
    /// </summary>
    [Fact]
    public async Task WhatTheSdkLooksAtThroughAnEnvironmentVariablePointingOutside_IsListedAgainAsItsValueChanges()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var name = $"DssHarnessGraphRow{Guid.NewGuid():N}";
        var secret = name + "_TOKEN";
        tree.Build.SdkTargetsMore = Looking(name) + Looking(secret);

        tree.Build.Variables[name] = outside.Path;
        tree.Build.Variables[secret] = outside.Path;
        var bound = await tree.BindAsync();

        Assert.DoesNotContain(bound["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(bound["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Put("App/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);

        tree.Build.Variables[secret] = outside.Combine("moved");
        tree.Put("App/notes.txt", "two\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);

        tree.Build.Variables[name] = outside.Combine("moved");
        tree.Put("App/notes.txt", "three\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An environment variable the SDK reads where no file sets it - choosing an import by a condition that looks at no path,
    /// or read only by an item group's condition - keys every project's listing by its value: a sync where it stands lists
    /// nothing again, and a change of either lists every project's item types again. What the SDK's files read so is kept
    /// once for every project under them, what no record keeps any more is removed, and where it is gone every project's
    /// item types are listed again and it is kept anew.
    /// </summary>
    [Fact]
    public async Task WhatTheSdkReadsOfTheEnvironmentByAConditionAlone_ListsEveryProjectAgainAsItChanges_KeptOnceForAll()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var chooser = $"DssHarnessGraphRow{Guid.NewGuid():N}";
        var gate = chooser + "Gate";
        tree.Build.SdkTargetsMore = $$"""
              <Import Project="x.props" Condition="'$({{chooser}})' == 'on'" />
              <ItemGroup Condition="'$({{gate}})' == 'on'">
                <None Include="y.txt" />
              </ItemGroup>

            """;
        var toolsets = temp.Combine("resolved", "toolsets");
        Directory.CreateDirectory(toolsets);
        File.WriteAllText(Path.Combine(toolsets, "old.json"), "{}\n");
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];

        tree.Build.Variables[chooser] = "off";
        tree.Build.Variables[gate] = "off";
        await tree.BindAsync();

        Assert.NotEqual("old.json", Path.GetFileName(Assert.Single(Directory.GetFiles(toolsets))));

        tree.Put("App/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);

        var kept = Assert.Single(Directory.GetFiles(toolsets));
        File.Delete(kept);
        tree.Put("App/notes.txt", "gone\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        Assert.Equal([kept], Directory.GetFiles(toolsets));

        tree.Build.Variables[chooser] = "on";
        tree.Put("App/notes.txt", "two\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));

        tree.Build.Variables[gate] = "on";
        tree.Put("App/notes.txt", "three\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// An environment variable only a target of the tree reads - the constants it gives the compiler, the type of the items a
    /// task's output makes - keys its project by its value though no evaluation outside a target reads it: a sync where it
    /// stands asks nothing again, and a change of it asks that project again, never another.
    /// </summary>
    [Theory]
    [InlineData("constants")]
    [InlineData("item type")]
    public async Task AnEnvironmentVariableOnlyATargetReads_AsksItsProjectAgainAsItChanges(string read)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var named = $"DssHarnessGraphRow{Guid.NewGuid():N}";
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["../Build/Extra.targets"] }.Text);
        tree.Put("Build/Extra.targets", read == "constants"
            ? $"<Project>\n  <Target Name=\"Extra\" BeforeTargets=\"CoreCompile\">\n    <PropertyGroup>\n      <DefineConstants>$(DefineConstants);$({named})</DefineConstants>\n    </PropertyGroup>\n  </Target>\n</Project>\n"
            : $"<Project>\n  <Target Name=\"Ship\">\n    <CreateItem Include=\"../Data/shipped.json\">\n      <Output TaskParameter=\"Include\" ItemName=\"$({named})\" />\n    </CreateItem>\n  </Target>\n</Project>\n");
        tree.Put("Data/shipped.json", "{}\n");

        tree.Build.Variables[named] = "Shipped";
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        await tree.BindAsync();

        Assert.Empty(Asked(tree, asked));

        tree.Build.Variables[named] = "Kept";
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// An environment variable a property function of the SDK gets by its name, though a file sets a property of that name
    /// before it, keys every project's listing by its value: a sync where it stands lists nothing again, and a change of it
    /// lists every project's item types again.
    /// </summary>
    [Fact]
    public async Task AVariableAFunctionOfTheSdkGetsByName_ListsEveryProjectAgainAsItChanges()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        var named = $"DssHarnessGraphRow{Guid.NewGuid():N}";
        tree.Build.SdkTargetsMore = $$"""
              <PropertyGroup>
                <{{named}}>set</{{named}}>
              </PropertyGroup>
              <Import Project="x.props" Condition="'$([System.Environment]::GetEnvironmentVariable(`{{named}}`))' == 'on'" />

            """;
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];

        tree.Build.Variables[named] = "off";
        await tree.BindAsync();

        tree.Put("App/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);

        tree.Build.Variables[named] = "on";
        tree.Put("App/notes.txt", "two\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A property function whose answer no state the tool keys tells - a time - that the SDK calls as it evaluates leaves
    /// every project's listing never kept, so never cached: each file of each project says so at its first line as a call
    /// whose answer no state tells, naming the call - never as a path the tool cannot watch, none being looked at -, and each
    /// sync asks every project again and lists its item types again, though nothing moved.
    /// </summary>
    [Fact]
    public async Task AFunctionNoStateTellsTheAnswerOf_LeavesEveryProjectsListingNeverKept()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkTargetsMore = """
              <PropertyGroup>
                <_Stamp>$([System.DateTime]::UtcNow.Ticks)</_Stamp>
              </PropertyGroup>

            """;
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        ExtractDynamic[] marked = [new(1, "its build for net10.0 depends on what a call answers that no state the tool keeps tells - its evaluation calls '[System.DateTime]::UtcNow', whose answer no state the tool keys tells - so what it answers is not watched", CodeGraphResolverMarks.PartlyBound)];

        var first = await tree.BindAsync();

        Assert.Equal(marked, first["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.Equal(marked, first["Other/Other.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A value of the registry the SDK's evaluation reads keys every project's listing by what is there: a sync where it stands
    /// lists nothing again; none there, an empty value and a value each list every project's item types again, none taken for
    /// another; and one that cannot be read lists them again and leaves each listing never kept, each file of each project
    /// saying where and why at its first line, so never cached: each project asked again at the next sync, nothing moved.
    /// </summary>
    [Fact]
    public async Task AValueOfTheRegistryTheSdkReads_KeysEveryListingByWhatIsThere_AndOneThatCannotBeReadIsNeverKept()
    {
        using var temp = new TempDirectory();
        var answer = RegistryRead.Of("off");
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)], registry: (_, _, _) => answer);
        tree.Build.SdkTargetsMore = Gated;
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        var why = $"its build for net10.0 depends on what is at a path the tool cannot watch - its evaluation reads the registry at '{GateKey}@Gate': access is denied - so what comes or goes there is not watched";

        await tree.BindAsync();

        tree.Put("App/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);

        foreach (var (step, read) in new[] { ("two", RegistryRead.Absent), ("three", RegistryRead.Of(string.Empty)), ("four", RegistryRead.Of("off")) })
        {
            answer = read;
            tree.Put("App/notes.txt", step + "\n");
            tree.Build.Started.Clear();
            await tree.BindAsync();

            Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        }

        answer = RegistryRead.Unreadable("access is denied");
        tree.Put("App/notes.txt", "five\n");
        tree.Build.Started.Clear();
        var denied = await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        Assert.Equal([new ExtractDynamic(1, why, CodeGraphResolverMarks.PartlyBound)], denied["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.Equal([new ExtractDynamic(1, why, CodeGraphResolverMarks.PartlyBound)], denied["Other/Other.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));

        // Never kept, so never cached: each project asked again at the next sync, though nothing moved, lists its item types again.
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A value of the registry that can be read as the listing is made but not as it is keyed leaves the listing never kept,
    /// its record saying why: the project asked again lists its item types again, and then says where and why - never a
    /// listing kept by a value it could not read.
    /// </summary>
    [Fact]
    public async Task AValueOfTheRegistryThatCannotBeReadAsAListingIsKeyed_LeavesItNeverKept()
    {
        using var temp = new TempDirectory();
        var asked = 0;
        using var tree = new Tree(temp, [Project("App", Plain)], registry: (_, _, _) => ++asked == 1 ? RegistryRead.Of("off") : RegistryRead.Unreadable("access is denied"));
        tree.Build.SdkTargetsMore = Gated;

        var first = await tree.BindAsync();

        Assert.DoesNotContain(first["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Contains("which cannot be read now: access is denied", File.ReadAllText(Assert.Single(Directory.GetFiles(temp.Combine("resolved", "projects")))), StringComparison.Ordinal);

        tree.Put("App/notes.txt", "one\n");
        tree.Build.Started.Clear();
        var again = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));
        Assert.Equal(
            [new ExtractDynamic(1, $"its build for net10.0 depends on what is at a path the tool cannot watch - its evaluation reads the registry at '{GateKey}@Gate': access is denied - so what comes or goes there is not watched", CodeGraphResolverMarks.PartlyBound)],
            again["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
    }

    /// <summary>
    /// A file outside the tree its evaluation imports - the SDK's targets - that cannot be read as the listing is keyed leaves
    /// the listing never kept, its record naming the file and what the read said, no file of the project marked: the next
    /// sync, nothing moved and the file read again, asks the project again and lists its item types again, keeping them; then
    /// nothing is asked until something moves.
    /// </summary>
    [Fact]
    public async Task AnImportOutsideTheTreeThatCannotBeReadAsAListingIsKeyed_LeavesItNeverKept_ItsRecordSayingWhy()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        var targets = Path.Combine(Path.GetDirectoryName(tree.Build.RoslynTargetsPath)!, "Sdks", "Microsoft.NET.Sdk", "Sdk", "Sdk.targets");
        tree.Files.Unreadable.Add(targets);

        var first = await tree.BindAsync();

        Assert.DoesNotContain(first["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Equal($"its evaluation imports '{targets}', which cannot be read now: it is held by another process", Unkeyed());

        tree.Files.Unreadable.Clear();
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));
        Assert.Null(Unkeyed());

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Empty(tree.Build.Started);

        // Why no key is made of the project's one listing, as its record holds it; null where one is.
        string? Unkeyed()
            => Assert.Single(Assert.IsType<CSharpProjectRecord>(JsonStateFile.Read<CSharpProjectRecord>(tree.Files, Assert.Single(Directory.GetFiles(temp.Combine("resolved", "projects"))))).Read.Builds).ItemTypes?.Unkeyed;
    }

    /// <summary>
    /// A global.json that names the dotnet root the build tool is run from (<c>$host$</c>), where which dotnet that is cannot
    /// be told, leaves each listing below it never kept, its record saying why: one whose place could not be looked for in
    /// the runner's own words, one that is nowhere as none found. Once it is told the listing is kept. Red where a search
    /// that could not be made is said as one that found none.
    /// </summary>
    [Theory]
    [InlineData(true, "whether 'dotnet' is there could not be established: 'locked' on the PATH could not be read")]
    [InlineData(false, "no 'dotnet' is found to run")]
    public async Task AGlobalJsonThatNamesTheDotnetRun_WhoseDotnetCannotBeTold_LeavesTheListingNeverKept_SayingWhy(bool unlocated, string said)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        tree.Put("global.json", "{ \"sdk\": { \"paths\": [ \"$host$\" ] } }\n");
        var file = temp.Combine("global.json");
        tree.Build.LocatedAs = command => new(
            command,
            unlocated ? DssHarness.Core.Hosts.ProgramFound.Unreadable : DssHarness.Core.Hosts.ProgramFound.Nowhere,
            Reason: unlocated ? "'locked' on the PATH could not be read" : null);

        await tree.BindAsync();

        Assert.Equal($"its global.json '{file}' names the dotnet root the build tool is run from ($host$), which cannot be told now: {said}", Unkeyed());

        tree.Build.LocatedAs = command => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, temp.Combine("dotnet-root", "dotnet"));
        await tree.BindAsync();

        Assert.Null(Unkeyed());

        // Why no key is made of the project's one listing, as its record holds it; null where one is.
        string? Unkeyed()
            => Assert.Single(Assert.IsType<CSharpProjectRecord>(JsonStateFile.Read<CSharpProjectRecord>(tree.Files, Assert.Single(Directory.GetFiles(temp.Combine("resolved", "projects"))))).Read.Builds).ItemTypes?.Unkeyed;
    }

    /// <summary>
    /// A call of the machine the SDK's evaluation makes keys each project's listing by what the build tool answers of the whole
    /// value it stands in, each property it reads filled with the project's own value: a sync where the machine answers as it
    /// did lists nothing again; an answer moved with no file moved is a move, and lists again only the projects whose value it
    /// is - each project's made of its own - and one every project's is made of lists every one again.
    /// </summary>
    [Fact]
    public async Task ACallOfTheMachine_KeysEachListingByWhatTheBuildToolAnswersOfIt_MadeOfTheProjectsOwnValues()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkTargetsMore = Asking;
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false }.Text.Replace("  </PropertyGroup>\n", "    <_RowPlatform>Windows</_RowPlatform>\n  </PropertyGroup>\n", StringComparison.Ordinal));
        tree.Build.Machine[OnWindows] = "True";
        tree.Build.Machine[SdkOf("Windows")] = "sdk-a";
        tree.Build.Machine[SdkOf(string.Empty)] = string.Empty;
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];

        var first = await tree.BindAsync();

        Assert.DoesNotContain(first["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Put("App/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);
        Assert.False(await tree.MovedAsync());

        tree.Build.Machine[SdkOf("Windows")] = "sdk-b";

        Assert.True(await tree.MovedAsync());

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([projects[0]], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Build.Machine[OnWindows] = "False";
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A member whose answer is made of the culture the build tool runs in, which the SDK's evaluation calls - a string's
    /// casing, two strings compared - keys each project's listing by the culture's name as the build tool answers it
    /// (<see cref="CSharpFunctions.Culture"/>), asked once a sync however many call it, in a run told to call any function a
    /// property names (<see cref="CSharpProjects.AllFunctions"/>), as the build tool refuses its own culture's otherwise
    /// (<see cref="MsbuildDouble.Unavailable"/>): each listing is kept, and a sync in the same culture lists nothing again;
    /// another culture, with no file moved, is a move and lists every project again. Red where the run is not told so: no
    /// listing is kept, and each sync lists again.
    /// </summary>
    [Fact]
    public async Task AMemberMadeOfTheCulture_KeysEachListingByTheCulturesName_AsTheBuildToolAnswersIt()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkTargetsMore = Casing;
        tree.Build.Machine[CSharpFunctions.Culture] = "en-US";
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];

        var first = await tree.BindAsync();

        Assert.DoesNotContain(first["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Equal(1, Regex.Count(Assert.Single(tree.Build.Machined).Text, "<_DssHarnessMachine[0-9]+>"));

        tree.Put("App/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.DoesNotContain(tree.Build.Started, Preprocesses);
        Assert.False(await tree.MovedAsync());

        tree.Build.Machine[CSharpFunctions.Culture] = "tr-TR";

        Assert.True(await tree.MovedAsync());

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A call of the machine the build tool will not make - a function it refuses to a property (<see cref="MsbuildDouble.Refused"/>,
    /// as it refuses one it does not make available), which fails its whole evaluation naming no line - leaves only the listings
    /// keyed by that call never kept, saying what the build tool said of it: a project that asks no such call is answered
    /// each other call, its listing kept, and a sync with no file moved lists it not again. Red where one such call left every
    /// call unanswered, as it did: every listing never kept, and each sync listed every project again.
    /// </summary>
    [Fact]
    public async Task ACallTheBuildToolWillNotMake_LeavesOnlyTheListingsKeyedByItNeverKept()
    {
        using var temp = new TempDirectory();
        const string Refused = "$([System.Globalization.CultureInfo]::CurrentCulture.Name)";
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkTargetsMore = $"  <PropertyGroup>\n    <_RowOs Condition=\"{OnWindows}\">on</_RowOs>\n  </PropertyGroup>\n";
        tree.Put("App/App.csproj.user", $"<Project>\n  <PropertyGroup>\n    <_RowCulture>{Refused}</_RowCulture>\n  </PropertyGroup>\n</Project>\n");
        tree.Build.Machine[OnWindows] = "True";
        tree.Build.Refused.Add("[System.Globalization.CultureInfo]::CurrentCulture");
        var file = temp.Combine("resolved", "machine", FileContentHash.OfText(tree.Build.RoslynTargetsPath)[..32] + ".proj");
        ExtractDynamic[] marked = [new(1, $"its build for net10.0 depends on what a run of its build tool did not tell this sync - its evaluation asks the machine in '{Refused}', which the build tool did not answer: MSBUILD : error MSB4185: The function \"CurrentCulture\" on type \"System.Globalization.CultureInfo\" is not available for execution as an MSBuild property function. [{Path.GetFileName(file)}] - so it is not watched until a run tells it", CodeGraphResolverMarks.PartlyBound)];

        var first = await tree.BindAsync();

        Assert.Equal(marked, first["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Put("Other/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));
    }

    /// <summary>
    /// What the machine answers is asked once a sync, however many projects ask it: one plain project for the toolset, started
    /// from the folder of its first project, holding each distinct call once - each project's made of its own value - as the
    /// judgement asks it of the records, and as the bind asks it of what the listings it made hold that the judgement did not.
    /// </summary>
    [Fact]
    public async Task WhatTheMachineAnswers_IsAskedOnceASync_EachDistinctCallOnce_HoweverManyProjectsAskIt()
    {
        using var temp = new TempDirectory();
        const int Count = 4;
        using var tree = new Tree(temp, [.. Enumerable.Range(0, Count).Select(at => Project($"P{at}", $"namespace P{at};\npublic static class C{at} {{ public static int Go() => {at}; }}\n"))]);
        tree.Build.SdkTargetsMore = Asking.Replace("$(_RowPlatform)", "$(MSBuildProjectDirectory)", StringComparison.Ordinal);
        tree.Build.Machine[OnWindows] = "True";

        for (var at = 0; at < Count; at++)
        {
            tree.Build.Machine[SdkOf(temp.Combine($"P{at}"))] = $"sdk{at}";
        }

        await tree.BindAsync();

        var (text, from) = Assert.Single(tree.Build.Machined);
        Assert.Equal(temp.Combine("P0"), from);
        Assert.Equal(Count + 1, Regex.Count(text, "<_DssHarnessMachine[0-9]+>"));

        tree.Put("P0/notes.txt", "one\n");
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(2, tree.Build.Machined.Count);
        Assert.Equal(Count + 1, Regex.Count(tree.Build.Machined[1].Text, "<_DssHarnessMachine[0-9]+>"));
        Assert.DoesNotContain(tree.Build.Started, Preprocesses);
    }

    /// <summary>
    /// An agent's tree that is the main checkout's, file for file, is bound as that one is with nothing asked of the build tool, and nothing kept
    /// of it; its first edit has it asked and bound itself, as any tree is. Where anything the main checkout's builds read moved since, or is otherwise where the
    /// agent's tree stands, that tree is asked itself at once, and what is otherwise is said, but where its files are not that one's. A new worktree was
    /// never restored: the SDK's look for the folder a restore writes to, and for the files there, finds nothing in it, and it is lent the binding all the same.
    /// </summary>
    /// <param name="otherwise">What is otherwise.</param>
    /// <param name="said">A part of what is said of it; null where nothing is.</param>
    [Theory]
    [InlineData("nothing", null)]
    [InlineData("nothing, never restored", null)]
    [InlineData("a file beside what a restore writes, in the main checkout alone", "obj/")]
    [InlineData("a file of the tree", null)]
    [InlineData("a variable of the environment", "the variable 'DssHarnessGraphRow'")]
    [InlineData("a project's settings git keeps out, in the main checkout alone", "App/App.csproj.user")]
    [InlineData("a source git keeps out, in the agent's tree alone", "a C# file git does not list")]
    [InlineData("a source git keeps out, another in each", "the content 'App/Local.cs' its builds read")]
    [InlineData("a build file above the agent's tree, below the main checkout", "'.worktrees/Directory.Build.props' stands above it")]
    [InlineData("the packages' versions above the agent's tree, below the main checkout", "'.worktrees/r1/Directory.Packages.props' stands above it")]
    [InlineData("a global.json above the agent's tree, below the main checkout", "global.json")]
    [InlineData("an analyzer configuration that ends at no root", "does not end at its root")]
    [InlineData("a tree beside the main checkout", "does not stand below the main checkout")]
    [InlineData("a bind of the main checkout under way", null)]
    [InlineData("no tree it was made from", null)]
    public async Task AnAgentsTreeThatIsTheMainCheckouts_IsBoundAsThatIs_AskingNothing_UntilAnythingIsOtherwise(string otherwise, string? said)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Lib", Lib)], root: "main");
        tree.Build.SdkTargetsMore = "  <Import Project=\"x.props\" Condition=\"'$(DssHarnessGraphRow)' == 'on'\" />\n"
            + "  <Import Project=\"$(MSBuildProjectDirectory)/obj/$(MSBuildProjectFile).*.props\" Condition=\"Exists('$(MSBuildProjectDirectory)/obj/')\" />\n";
        var lent = otherwise.StartsWith("nothing", StringComparison.Ordinal);
        var main = temp.Combine("main");
        var agents = otherwise == "a tree beside the main checkout" ? temp.Combine("a1") : temp.Combine("main", ".worktrees", "r1", "a1");

        if (otherwise == "a source git keeps out, another in each")
        {
            File.WriteAllText(Path.Combine(main, "App", "Local.cs"), "namespace App;\npublic static class Local { }\n");
        }

        if (otherwise == "an analyzer configuration that ends at no root")
        {
            tree.Put(".editorconfig", "[*.cs]\nindent_size = 4\n");
        }

        await tree.BindAsync();

        if (otherwise == "a file beside what a restore writes, in the main checkout alone")
        {
            File.WriteAllText(Path.Combine(main, "App", "obj", "App.csproj.more.props"), "<Project />\n");
        }

        await tree.BindAsync();
        var restores = $"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}";

        foreach (var file in Directory.EnumerateFiles(main, "*", SearchOption.AllDirectories).ToList())
        {
            if (file.Contains(restores, StringComparison.Ordinal) && otherwise is ("nothing, never restored" or "a file beside what a restore writes, in the main checkout alone"))
            {
                continue;
            }

            var to = Path.Combine(agents, Path.GetRelativePath(main, file));
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            File.Copy(file, to);
        }

        switch (otherwise)
        {
            case "a variable of the environment":
                tree.Build.Variables["DssHarnessGraphRow"] = "off";
                break;
            case "a project's settings git keeps out, in the main checkout alone":
                File.WriteAllText(Path.Combine(main, "App", "App.csproj.user"), "<Project />\n");
                break;
            case "a source git keeps out, in the agent's tree alone":
                File.WriteAllText(Path.Combine(agents, "App", "Local.cs"), "namespace App;\n");
                break;
            case "a source git keeps out, another in each":
                File.WriteAllText(Path.Combine(agents, "App", "Local.cs"), "namespace App;\npublic static class Other { }\n");
                break;
            case "a build file above the agent's tree, below the main checkout":
                File.WriteAllText(temp.Combine("main", ".worktrees", "Directory.Build.props"), "<Project />\n");
                break;
            case "the packages' versions above the agent's tree, below the main checkout":
                File.WriteAllText(temp.Combine("main", ".worktrees", "r1", "Directory.Packages.props"), "<Project />\n");
                break;
            case "a global.json above the agent's tree, below the main checkout":
                File.WriteAllText(temp.Combine("main", ".worktrees", "r1", "global.json"), "{}\n");
                break;
            case "a bind of the main checkout under way":
                File.Delete(CSharpResolver.IndexFile(temp.Combine("resolved")));
                break;
        }

        var view = tree.ViewAt(agents, main, temp.Combine("agents"), madeFrom: otherwise != "no tree it was made from", otherwise == "a file of the tree" ? "App/App.cs" : null);
        tree.Build.Started.Clear();
        var judged = await tree.Resolver.JudgeAsync(view, TestContext.Current.CancellationToken);

        Assert.Equal((lent, said is null), (judged.LentWhole, judged.NotLent is null));
        Assert.Contains(said ?? string.Empty, judged.NotLent ?? string.Empty, StringComparison.Ordinal);
        Assert.Equal(lent, await tree.Resolver.LentAsync(view, TestContext.Current.CancellationToken) && judged.LentWhole);

        if (!lent)
        {
            Assert.NotEmpty(judged.Projects);
            return;
        }

        Assert.Empty(judged.Projects);
        Assert.Empty(tree.Build.Started);
        Assert.False(Directory.Exists(temp.Combine("agents")));

        // Its first edit: asked and bound itself.
        var edited = await tree.Resolver.JudgeAsync(tree.ViewAt(agents, main, temp.Combine("agents"), madeFrom: true, "App/App.cs"), TestContext.Current.CancellationToken);
        Assert.False(edited.LentWhole);
        Assert.Equal(["App/App.csproj", "Lib/Lib.csproj"], edited.Projects);

        // A sync that judges the tree again says what the last judgement does, never that it is lent still.
        var preparation = tree.Preparation();
        await preparation.JudgedAsync(tree.Resolver, view, TestContext.Current.CancellationToken);
        Assert.Equal((true, null), preparation.Lending[CSharpExtractor.Name]);
        await preparation.JudgedAsync(tree.Resolver, tree.ViewAt(agents, main, temp.Combine("agents"), madeFrom: true, "App/App.cs"), TestContext.Current.CancellationToken);
        Assert.Equal((false, null), preparation.Lending[CSharpExtractor.Name]);
    }

    /// <summary>
    /// What the machine answered at one sync is taken at the next, no build tool started for it, while what it stands on stayed; once a
    /// variable moved it is asked again, and a call nothing is known to move is asked at each.
    /// </summary>
    [Fact]
    public async Task WhatTheMachineAnswered_IsTakenAtTheNextSync_UntilWhatItStandsOnMoves()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain)]);
        const string Unknown = "$([System.Environment]::ProcessorCount)";
        tree.Build.SdkTargetsMore = $"  <PropertyGroup>\n    <_RowOs Condition=\"{OnWindows}\">on</_RowOs>\n  </PropertyGroup>\n";
        tree.Build.Machine[OnWindows] = "True";
        tree.Build.Machine[Unknown] = "8";
        tree.Build.LocatedAs = command => new(command, DssHarness.Core.Hosts.ProgramFound.OnPath, temp.Combine("dotnet", "dotnet"));
        tree.Resolver.Asker.AskThrough("program", (_, _) => Task.FromResult(((string?)temp.Combine("dotnet", "sdk"), (string?)null)));
        await tree.BindAsync();
        Assert.Single(tree.Build.Machined);

        tree.Edit("App/App.cs", Plain + "// one\n");
        await tree.BindAsync();
        Assert.Single(tree.Build.Machined);

        tree.Build.Variables["DssHarnessRow"] = "moved";
        tree.Edit("App/App.cs", Plain + "// two\n");
        await tree.BindAsync();
        Assert.Equal(2, tree.Build.Machined.Count);

        tree.Put("App/App.csproj.user", $"<Project>\n  <PropertyGroup>\n    <_RowCount>{Unknown}</_RowCount>\n  </PropertyGroup>\n</Project>\n");
        await tree.BindAsync();
        var before = tree.Build.Machined.Count;
        tree.Edit("App/App.cs", Plain + "// three\n");
        await tree.BindAsync();

        Assert.Equal(before + 1, tree.Build.Machined.Count);
        Assert.Contains("ProcessorCount", tree.Build.Machined[^1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain("IsOSPlatform", tree.Build.Machined[^1].Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Where the build tool gives no answer of the calls of the machine - its evaluation fails at no call's line, and so does
    /// each call's asked alone - every listing keyed by them is never kept, each file of
    /// each project saying which call and what the build tool said at its first line: as the listing is made; and as a record
    /// kept is judged, which asks the project again and lists it again - the judgement's evaluation the sync's one, with each
    /// of its two calls asked alone after it, none asked of a listing never kept. A listing never kept so is never cached, nor what the toolset's own files read where none of
    /// theirs settles it: each project is asked again at the next sync, no file moved, and kept again once the build tool
    /// answers, what the toolset's files read kept with it.
    /// </summary>
    [Fact]
    public async Task CallsOfTheMachineTheBuildToolDoesNotAnswer_LeaveEachListingKeyedByThemNeverKept_SayingWhy()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkTargetsMore = Asking + $$"""
              <Import Project="x.props" Condition="'$(DssHarnessGraphRow{{Guid.NewGuid():N}})' == 'on'" />

            """;
        var toolsets = temp.Combine("resolved", "toolsets");
        var file = temp.Combine("resolved", "machine", FileContentHash.OfText(tree.Build.RoslynTargetsPath)[..32] + ".proj");
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];
        var said = $"{file}(1,2): error MSB4025: The project file could not be loaded.";
        ExtractDynamic[] marked = [new(1, $"its build for net10.0 depends on what a run of its build tool did not tell this sync - its evaluation asks the machine in '{Sdk}', which the build tool did not answer: {Path.GetFileName(file)}(1,2): error MSB4025: The project file could not be loaded. - so it is not watched until a run tells it", CodeGraphResolverMarks.PartlyBound)];
        tree.Build.Fail(file, MsbuildStep.Machine, said);

        var failed = await tree.BindAsync();

        Assert.Equal(marked, failed["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.Equal(marked, failed["Other/Other.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.False(Directory.Exists(toolsets) && Directory.EnumerateFiles(toolsets).Any());

        tree.Build.Started.Clear();

        Assert.True(await tree.MovedAsync());
        Assert.DoesNotContain(tree.Build.Started, request => Machines(request) || Passes(request));

        tree.Build.Unanswer(file, MsbuildStep.Machine);
        tree.Build.Machine[OnWindows] = "True";
        tree.Build.Machine[SdkOf(string.Empty)] = string.Empty;
        tree.Build.Started.Clear();
        var answered = await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        Assert.DoesNotContain(answered["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(answered["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Single(Directory.GetFiles(toolsets));
        Assert.False(await tree.MovedAsync());

        tree.Build.Fail(file, MsbuildStep.Machine, said);
        tree.Build.Started.Clear();
        var judged = await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
        Assert.Equal(3, tree.Build.Started.Count(Machines));
        Assert.Equal(marked, judged["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
    }

    /// <summary>
    /// A call of the machine the evaluation's property pass makes reads each property as it stood where the call is made, as
    /// the build tool reads it - a version the SDK's props read before the project sets it, as the SDK reads
    /// <c>TargetPlatformVersion</c> before it sets it - and keys each listing by what the build tool answers of that, never of
    /// the property's final value; a call an item makes, read once every property is set, by the final value. A move of the
    /// answer of the final value the first never reads is no move; a move of the answer of what each read lists again each
    /// project that read it.
    /// </summary>
    [Fact]
    public async Task ACallOfThePropertyPass_KeysEachListingByThePropertiesAsTheyStoodWhereItIsMade_AnItemsCallByTheirFinalValues()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkPropsMore = $$"""
              <PropertyGroup>
                <_RowSdk>{{SdkAtVersion}}</_RowSdk>
              </PropertyGroup>

            """;
        tree.Build.SdkTargetsMore = $$"""
              <ItemGroup>
                <None Include="{{NameAtVersion}}" />
              </ItemGroup>

            """;
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false }.Text.Replace("  </PropertyGroup>\n", "    <_RowVersion>0.0</_RowVersion>\n  </PropertyGroup>\n", StringComparison.Ordinal));
        tree.Build.Machine[SdkOfVersion(string.Empty)] = "sdk-a";
        tree.Build.Machine[SdkOfVersion("0.0")] = "sdk-z";
        tree.Build.Machine[NameOfVersion(string.Empty)] = "name-a";
        tree.Build.Machine[NameOfVersion("0.0")] = "name-z";
        string[] projects = [temp.Combine("App", "App.csproj"), temp.Combine("Other", "Other.csproj")];

        var first = await tree.BindAsync();

        Assert.DoesNotContain(first["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Build.Machine[SdkOfVersion("0.0")] = "sdk-y";

        Assert.False(await tree.MovedAsync());

        tree.Build.Machine[NameOfVersion(string.Empty)] = "name-b";

        Assert.True(await tree.MovedAsync());

        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal([projects[1]], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Build.Machine[SdkOfVersion(string.Empty)] = "sdk-b";
        tree.Build.Started.Clear();
        await tree.BindAsync();

        Assert.Equal(projects, tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A call of the machine the evaluation never makes - in a property's value whose condition does not hold, in a
    /// <c>When</c>'s condition after one that was taken - is never asked, whatever it would answer: the copy of each project's
    /// property pass the build tool evaluates, from the project's folder with the preprocessed run's own properties - what
    /// the project's response files give the evaluation first, as every run of it is given, here nothing -, tells it was not
    /// made, and no call is asked of the machine. The <c>When</c>'s call stands outside the condition's quotes, as a project
    /// writes one whose arguments are quoted: MSBuild's condition scanner ends a quoted string at its next apostrophe, a
    /// <c>$(</c> in it no exception (<see cref="MSBuildArguments.ConditionCut"/>), so a call quoted whole with an argument of
    /// its own quoted is a condition it refuses as ill-formed. The copy holds no target element and no item group, and it and
    /// what it was asked by are gone after.
    /// </summary>
    [Fact]
    public async Task ACallTheEvaluationNeverMakes_IsNeverAskedOfTheMachine()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("Directory.Build.rsp", "-v:q\n");
        tree.Build.SdkPropsMore = $$"""
              <PropertyGroup>
                <_RowNever Condition="'$(_RowGate)' == 'on'">{{SdkAtVersion}}</_RowNever>
              </PropertyGroup>
              <Choose>
                <When Condition="'$(_RowGate)' == ''" />
                <When Condition="{{NameAtVersion}} == 'x'" />
              </Choose>

            """;

        var bound = await tree.BindAsync();

        Assert.DoesNotContain(bound["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(bound["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.Empty(tree.Build.Machined);
        Assert.Equal([temp.Combine("App"), temp.Combine("Other")], tree.Build.Passed.Select(pass => pass.From).Order(StringComparer.Ordinal));
        Assert.All(tree.Build.Passed, pass => Assert.Equal(["-Property:TargetFramework=net10.0", .. CSharpProjects.DesignProperties], pass.Given));

        // By the element's name: the copy holds the project's properties, TargetFramework among them.
        Assert.All(tree.Build.Passed, pass => Assert.DoesNotContain(System.Xml.Linq.XDocument.Parse(pass.Text).Descendants(), element => element.Name.LocalName is "Target" or "ItemGroup"));
        Assert.All(tree.Build.Started.Where(Passes), request => Assert.False(File.Exists(MsbuildDouble.Given(request)[1]) || File.Exists(request.Arguments[^1][1..])));
    }

    /// <summary>
    /// A global property a response file the build tool reads sets is one the copy of each project's property pass is given
    /// as every run is, first: a call of the machine made under a condition it decides is made, and asked of the machine.
    /// </summary>
    [Fact]
    public async Task AGlobalPropertyAResponseFileSets_IsGivenTheCopyOfThePropertyPass_SoACallItDecidesIsAsked()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("Directory.Build.rsp", "-p:_RowGate=on\n");
        tree.Build.SdkPropsMore = $$"""
              <PropertyGroup>
                <_RowMade Condition="'$(_RowGate)' == 'on'">{{SdkAtVersion}}</_RowMade>
              </PropertyGroup>

            """;
        tree.Build.Machine[SdkOfVersion(string.Empty)] = "sdk-a";

        var bound = await tree.BindAsync();

        Assert.DoesNotContain(bound["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(bound["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.NotEmpty(tree.Build.Machined);
        Assert.All(tree.Build.Passed, pass => Assert.Equal(["-Property:_RowGate=on", "-Property:TargetFramework=net10.0", .. CSharpProjects.DesignProperties], pass.Given));
        Assert.Equal([temp.Combine("App"), temp.Combine("Other")], tree.Build.Passed.Select(pass => pass.From).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Where the copy of a project's property pass gives no answer, or none of a value it is asked, its listing is never kept,
    /// each file of the project saying so and what the build tool said at its first line, the other project's kept: never
    /// cached, the project is asked again at the next sync, no file moved, and kept again once the copy answers.
    /// </summary>
    [Fact]
    public async Task ACopyOfThePropertyPassThatGivesNoAnswer_LeavesItsListingNeverKept_SayingWhy()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkTargetsMore = Asking;
        tree.Build.Machine[OnWindows] = "True";
        tree.Build.Machine[SdkOf(string.Empty)] = string.Empty;
        var app = temp.Combine("App", "App.csproj");
        tree.Build.Fail(app, MsbuildStep.PropertyPass, "error MSB4025: row");

        var failed = await tree.BindAsync();

        Assert.Equal([Untold("error MSB4025: row")], failed["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
        Assert.DoesNotContain(failed["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        tree.Build.Started.Clear();

        Assert.True(await tree.MovedAsync());

        tree.Build.Answer(app, MsbuildStep.PropertyPass, new ProcessResult(0, "{\"Properties\":{}}\n", string.Empty, TimeSpan.Zero, TimedOut: false));
        tree.Build.Started.Clear();
        var unsaid = await tree.BindAsync();

        Assert.Equal([app], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));
        Assert.Equal([Untold("its answer gives no value of '_DssHarnessAt0'")], unsaid["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));

        tree.Build.Unanswer(app, MsbuildStep.PropertyPass);
        tree.Build.Started.Clear();
        var answered = await tree.BindAsync();

        Assert.Equal([app], tree.Build.Started.Where(Preprocesses).Select(request => MsbuildDouble.Given(request)[1]));
        Assert.DoesNotContain(answered["App/App.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.False(await tree.MovedAsync());

        // The mark of a file whose project's copy of its property pass did not tell, saying what the build tool said.
        static ExtractDynamic Untold(string said)
            => new(1, $"its build for net10.0 depends on what a run of its build tool did not tell this sync - its evaluation looks with what each property held where its property pass reads it, which the copy of that pass the build tool evaluates did not tell: {said} - so it is not watched until a run tells it", CodeGraphResolverMarks.PartlyBound);
    }

    /// <summary>
    /// What the SDK's targets ask the machine (<see cref="Sdk"/>, <see cref="OnWindows"/>): where the platform SDK of the
    /// project's <c>_RowPlatform</c> is, which a property holds, and whether it runs on Windows, which a property's condition
    /// asks.
    /// </summary>
    private const string Asking = $$"""
          <PropertyGroup>
            <_RowSdk>{{Sdk}}</_RowSdk>
            <_RowOs Condition="{{OnWindows}}">on</_RowOs>
          </PropertyGroup>

        """;

    /// <summary>Where the platform SDK of the project's <c>_RowPlatform</c> is, as the SDK's targets ask it (<see cref="Asking"/>).</summary>
    private const string Sdk = "$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation($(_RowPlatform), 10.0))";

    /// <summary>Whether the machine runs Windows, as the SDK's targets ask it (<see cref="Asking"/>).</summary>
    private const string OnWindows = "$([MSBuild]::IsOSPlatform('Windows'))";

    /// <summary>What the SDK's targets set by members whose answer is made of the culture: a string's casing, two strings compared, a casing alike in every culture.</summary>
    private const string Casing = """
          <PropertyGroup>
            <_RowCasing>$(_RowPlatform.ToUpper())</_RowCasing>
            <_RowOrder>$([System.String]::Compare('a', 'B'))</_RowOrder>
            <_RowInvariant>$(_RowPlatform.ToUpperInvariant())</_RowInvariant>
          </PropertyGroup>

        """;

    /// <summary>Where the platform SDK of Windows of the version <c>_RowVersion</c> holds is, as the SDK asks it.</summary>
    private const string SdkAtVersion = "$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation('Windows', $(_RowVersion)))";

    /// <summary>The name of the platform SDK of Windows of the version <c>_RowVersion</c> holds, as the SDK asks it.</summary>
    private const string NameAtVersion = "$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKDisplayName('Windows', $(_RowVersion)))";

    /// <summary><see cref="SdkAtVersion"/> as the plain project of calls of the machine makes it of <paramref name="version"/>.</summary>
    private static string SdkOfVersion(string version) => $"$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation('Windows', {version}))";

    /// <summary><see cref="NameAtVersion"/> as the plain project of calls of the machine makes it of <paramref name="version"/>.</summary>
    private static string NameOfVersion(string version) => $"$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKDisplayName('Windows', {version}))";

    /// <summary><see cref="Sdk"/> as the plain project of calls of the machine makes it of <paramref name="platform"/>.</summary>
    private static string SdkOf(string platform) => $"$([Microsoft.Build.Utilities.ToolLocationHelper]::GetPlatformSDKLocation({platform}, 10.0))";

    /// <summary>The key of the registry the SDK's targets read a value of (<see cref="Gated"/>).</summary>
    private const string GateKey = @"HKEY_CURRENT_USER\Software\DssHarnessRow";

    /// <summary>What the SDK's targets read of the registry: a value at <see cref="GateKey"/> choosing an import by its condition.</summary>
    private const string Gated = $$"""
          <Import Project="x.props" Condition="'$(Registry:{{GateKey}}@Gate)' == 'on'" />

        """;

    /// <summary>What the SDK's targets look at through the environment variable <paramref name="name"/>: an import, and its condition, of a path a property function makes on its value.</summary>
    private static string Looking(string name) => $$"""
          <Import Project="$([MSBuild]::NormalizePath($({{name}}), 'x.props'))" Condition="Exists('$([MSBuild]::NormalizePath($({{name}}), 'x.props'))')" />

        """;

    /// <summary>
    /// A file that comes in the folder of an additional file a project names outside its own - where a glob of its build may
    /// take it - asks the build tool again of that project, and of no other.
    /// </summary>
    [Fact]
    public async Task AFileThatCameBesideAnAdditionalFileOutsideItsProject_AsksItsProjectAgain_AndNoOther()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain, additional: ["Shared/words.txt"]), Project("Other", Other)]);
        tree.Put("Shared/words.txt", "one\n");
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put("Shared/more.txt", "two\n");
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// A file of a project's folder no build compiles, edited, has the project asked again and nothing bound: its builds are
    /// given the command lines they were, so no extract of a source of it is read to tell which builds compile it - by the process
    /// that bound it and by one that begins after. One whose edit comes with
    /// another command line reads them, as its builds may compile others. Red where every extract of a project asked again is read.
    /// </summary>
    /// <param name="restarted">Whether a process that begins after binds the change.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileNoBuildCompilesEdited_HasItsProjectAskedAgain_AndNoExtractOfItsSourcesRead(bool restarted)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"], additional: ["App/notes.md"])]);
        tree.Put("App/notes.md", "one\n");
        await tree.BindAsync();
        var (asked, held) = (tree.Build.Started.Count, tree.HeldOf("App/App.cs"));

        if (restarted)
        {
            tree.Restart();
        }

        tree.Extracts.Clear();
        tree.Put("App/notes.md", "two\n");
        await tree.BindAsync(new HashSet<string>(["App/notes.md"], StringComparer.Ordinal));

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
        Assert.Empty(tree.Wholes);
        Assert.DoesNotContain(tree.Extracts, path => path.EndsWith(".cs", StringComparison.Ordinal));
        Assert.Same(held, tree.HeldOf("App/App.cs"));
        Assert.False(await tree.MovedAsync());

        tree.Build.Amends(temp.Combine("App", "App.csproj"), arguments => [.. arguments, "/define:MORE"]);
        tree.Extracts.Clear();
        tree.Put("App/notes.md", "three\n");
        await tree.BindAsync(new HashSet<string>(["App/notes.md"], StringComparer.Ordinal));

        Assert.Contains("App/App.cs", tree.Extracts);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A file edited inside a body is bound again alone, its project compiled with what it references - no source of a
    /// project that references it read; one that shows another thing binds again each file that names it there too, and no
    /// other; and what a project's code names in another is bound to its declaration there whichever moved. The generators of the moved project alone run again, on
    /// its build's compilation - its build runs the SDK's regular-expression generator - none of its sources read for them.
    /// </summary>
    [Fact]
    public async Task AFileThatMoved_BindsAgainWhatItMayMoveAlone_CompilingWhatThatNeeds()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;
        tree.Files.Read.Clear();

        tree.Edit("Lib/Lib.cs", Lib.Replace("=> 1", "=> 2", StringComparison.Ordinal));
        var lib = await tree.BindAsync();

        Assert.Equal([("exec", temp.Combine("Lib"))], Started(tree, asked));
        Assert.Equal([temp.Combine("Lib", "Lib.cs")], tree.Files.Read);
        Assert.NotSame(first["Lib/Lib.cs"].Extract, lib["Lib/Lib.cs"].Extract);
        Assert.Same(first["App/App.cs"].Extract, lib["App/App.cs"].Extract);
        Assert.Same(first["Other/Other.cs"].Extract, lib["Other/Other.cs"].Extract);

        tree.Files.Read.Clear();
        asked = tree.Build.Started.Count;
        tree.Edit("Lib/Lib.cs", Lib.Replace("Make()", "Make(int size = 1)", StringComparison.Ordinal));
        var shown = await tree.BindAsync();

        // The generators of what references it are given its metadata, which moved: they run too.
        Assert.Equal([("exec", temp.Combine("App")), ("exec", temp.Combine("Lib"))], Started(tree, asked).Order());
        Assert.Equal([temp.Combine("App", "App.cs"), temp.Combine("Lib", "Lib.cs")], tree.Files.Read.Order(StringComparer.Ordinal));
        Assert.NotSame(lib["App/App.cs"].Extract, shown["App/App.cs"].Extract);
        Assert.Same(lib["Other/Other.cs"].Extract, shown["Other/Other.cs"].Extract);
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make(int)"], Targets(shown["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));

        tree.Files.Read.Clear();
        asked = tree.Build.Started.Count;
        tree.Edit("App/App.cs", App + "// moved\n");
        var app = await tree.BindAsync();

        Assert.Equal([("exec", temp.Combine("App"))], Started(tree, asked));
        Assert.Equal([temp.Combine("App", "App.cs"), temp.Combine("Lib", "Lib.cs")], tree.Files.Read.Order(StringComparer.Ordinal));
        Assert.NotSame(shown["App/App.cs"].Extract, app["App/App.cs"].Extract);
        Assert.Same(shown["Lib/Lib.cs"].Extract, app["Lib/Lib.cs"].Extract);
        Assert.Same(shown["Other/Other.cs"].Extract, app["Other/Other.cs"].Extract);
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make(int)"], Targets(app["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
    }

    /// <summary>
    /// A project whose build runs another project of the tree's output as an analyzer - a source generator of the
    /// repository's, which no reference of it names - is keyed by that project's key: a move of what the generator is compiled
    /// with binds again the project that runs it, as a move of a project it references does, and no other. A source of it edited
    /// binds nothing of that project: it runs the assembly last built, which is as it was.
    /// </summary>
    [Fact]
    public async Task WhatAGeneratorProjectIsCompiledWithThatMoved_BindsAgainEachProjectThatRunsIt()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", Plain, generators: ["Lib"]), Project("Other", Other)]);
        var first = await tree.BindAsync();

        tree.Edit("Lib/Lib.cs", Lib.Replace("=> 1", "=> 2", StringComparison.Ordinal));
        var moved = await tree.BindAsync();

        Assert.NotSame(first["Lib/Lib.cs"].Extract, moved["Lib/Lib.cs"].Extract);
        Assert.Same(first["App/App.cs"].Extract, moved["App/App.cs"].Extract);

        tree.Build.Amends(temp.Combine("Lib", "Lib.csproj"), arguments => [.. arguments, "/define:MORE"]);
        tree.Put("Lib/notes.txt", "one\n");
        var defined = await tree.BindAsync();

        Assert.NotSame(moved["Lib/Lib.cs"].Extract, defined["Lib/Lib.cs"].Extract);
        Assert.NotSame(moved["App/App.cs"].Extract, defined["App/App.cs"].Extract);
        Assert.Same(first["Other/Other.cs"].Extract, defined["Other/Other.cs"].Extract);
    }

    /// <summary>
    /// An analyzer a build runs that cannot be read - the output of a generator project of the repository's not built yet, a
    /// file that is no assembly - leaves the build compiled without what it writes: each file of it says so at its first line,
    /// naming the analyzer and why, and no file of another project does. Nothing is asked again while the analyzer stands as
    /// it was; as it comes, its project alone is asked again, and says what it is now.
    /// </summary>
    [Fact]
    public async Task AnAnalyzerABuildRunsThatCannotBeRead_MarksEachOfItsFilesNamingIt_TillItComes()
    {
        const string Analyzer = "Lib/bin/Debug/net10.0/Lib.dll";
        static ExtractDynamic Unread(string why) => new(1, $"its build for net10.0 is compiled without what its generators write: its analyzer '{Analyzer}' {why}", CodeGraphResolverMarks.PartlyBound);

        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", Plain, generators: ["Lib"]), Project("Other", Other)]);
        var first = await tree.BindAsync();

        Assert.Contains(Unread(CSharpGenerators.NoFile + ", for no sync builds a generator of the repository's: a build of its project does, and the next sync takes it up"), first["App/App.cs"].Extract.Dynamic);
        Assert.DoesNotContain(first["Lib/Lib.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);
        Assert.DoesNotContain(first["Other/Other.cs"].Extract.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound);

        var asked = tree.Build.Started.Count;
        var again = await tree.BindAsync();

        Assert.Empty(Asked(tree, asked));
        Assert.Same(first["App/App.cs"].Extract, again["App/App.cs"].Extract);

        var built = temp.Combine("Lib", "bin", "Debug", "net10.0", "Lib.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(built)!);
        File.WriteAllText(built, "no assembly\n");
        asked = tree.Build.Started.Count;
        var come = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
        Assert.Equal([Unread(CSharpGenerators.NoAssembly)], come["App/App.cs"].Extract.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.PartlyBound));
    }

    /// <summary>
    /// A reference's path is compared with what a project's build writes as the tree's file system compares paths, asked of
    /// it, never of the system the tool runs on: a reference naming a project's output in another case is that project's
    /// where the file system finds a name in any case, and the assembly there, code outside, where it tells the cases apart -
    /// whichever the system's own file system does.
    /// </summary>
    /// <param name="flips">Whether the tree's file system compares paths the other way round than the system's own does.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReferenceByPathInAnotherCase_IsTheProjectsWhoseBuildWritesIt_AsTheTreesFileSystemComparesPaths(bool flips)
    {
        using var temp = new TempDirectory();
        var named = temp.Combine("Lib", "BIN", "Debug", "net10.0", "Lib.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(named)!);
        File.WriteAllBytes(named, MsbuildDouble.Emit("Lib", Lib));
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, assemblies: [named])]);
        tree.Files.FlipsCase = flips;
        var folded = PathCase.In(tree.Files, temp.Path).Equals("a", "A");

        var bound = await tree.BindAsync();

        Assert.Equal([folded ? "csharp:/Lib/Lib.Thing.Make()" : CodeGraphOutside.Of("Lib", "M:Lib.Thing.Make")], Targets(bound["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
    }

    /// <summary>
    /// A restore's cache names the project it restored as the tree's file system compares paths, asked of it: in another case,
    /// the project's own where the file system finds a name in any case, another's where it tells the cases apart.
    /// </summary>
    [Fact]
    public void ARestoresCacheNamingItsProjectInAnotherCase_IsItsOwn_AsTheTreesFileSystemComparesPaths()
    {
        using var temp = new TempDirectory();
        var files = new ReadKeeping(new PhysicalFileSystem(FilePermissionsFactory.Create())) { FlipsCase = true };
        var project = temp.WriteFile(Path.Combine("App", "App.csproj"), "<Project />\n");
        var obj = temp.Combine("App", "obj");
        Directory.CreateDirectory(obj);
        var assets = Path.Combine(obj, "project.assets.json");
        File.WriteAllText(assets, "{}");
        File.WriteAllText(Path.Combine(obj, "App.csproj" + CSharpSdkReads.PropsEnding), "<Project />\n");
        File.WriteAllText(Path.Combine(obj, "App.csproj" + CSharpSdkReads.TargetsEnding), "<Project />\n");
        File.WriteAllText(Path.Combine(obj, "App.csproj" + CSharpPreparation.GraphEnding), "{\"version\":1}");
        var graph = JsonNode.Parse("{\"version\":1}");
        File.WriteAllText(Path.Combine(obj, CSharpPreparation.NoOpCache), new JsonObject { ["success"] = true, ["projectFilePath"] = temp.Combine("App", "APP.CSPROJ"), ["expectedPackageFiles"] = new JsonArray() }.ToJsonString());

        Assert.Equal(PathCase.In(files, temp.Combine("App")).Equals("a", "A"), CSharpPreparation.IsCurrent(files, project, assets, graph));
    }

    /// <summary>
    /// Whether what a toolset's file looks at is built on a folder of the tree is told as the tree's file system compares
    /// paths, never as the system the tool runs on does: a property whose value is the root spelled in another case points
    /// into the tree where that file system finds a name in any case, so the listing is never kept, and nowhere in it where
    /// it tells the cases apart, so the toolset's key covers it.
    /// </summary>
    [Fact]
    public void APathBelowTheRootInAnotherCase_IsTheTreesAsTheTreesFileSystemComparesPaths()
    {
        using var temp = new TempDirectory();
        using var toolset = new TempDirectory();
        var files = new ReadKeeping(new PhysicalFileSystem(FilePermissionsFactory.Create())) { FlipsCase = true };
        var root = temp.Combine("Tree");
        Directory.CreateDirectory(Path.Combine(root, "App"));
        var folded = PathCase.In(files, root).Equals("a", "A");
        var probes = new List<CSharpProbe>();
        CSharpProbes.Tag("""<Import Project="$([MSBuild]::NormalizePath($(InTree), 'shared.props'))" />""", toolset.Combine("sdk", "Sdk.targets"), probes);

        var unkept = CSharpListingProbes.Expand(probes, new Dictionary<string, string> { ["InTree"] = temp.Combine("TREE", "build") }, Path.Combine(root, "App", "App.csproj"), files, null, _ => false, root).Unkept;

        Assert.Equal(folded, unkept is not null);
    }

    /// <summary>
    /// The NuGet configuration a project's restore is given is looked for at its folder and above, up to the tree's root as the
    /// tree's file system compares paths, asked of it: a root spelled in another case is the folder it stands for where the
    /// file system finds a name in any case, so none above it is taken; and no folder of the walk where it tells the cases
    /// apart, so one above is.
    /// </summary>
    [Fact]
    public async Task TheRootARestoresConfigurationIsLookedForUpTo_IsComparedAsTheTreesFileSystemComparesPaths()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var files = new ReadKeeping(new PhysicalFileSystem(FilePermissionsFactory.Create())) { FlipsCase = true };
        temp.WriteFile("nuget.config", "<configuration />\n");
        var root = temp.Combine("Tree");
        Directory.CreateDirectory(Path.Combine(root, "App"));
        var folded = PathCase.In(files, root).Equals("a", "A");

        var arguments = Assert.IsType<ResolverCommand.Told>(await new CSharpPreparation(files, new CSharpProjects(build, files, TestHost.System, []), "offline").PrepareAsync(temp.Combine("TREE", "App", "App.csproj"), root, TestContext.Current.CancellationToken)).Arguments;
        var given = folded ? "RestoreSources=offline" : $"RestoreConfigFile={MSBuildArguments.Switched(temp.Combine("nuget.config"))}";

        Assert.Equal(["msbuild", temp.Combine("TREE", "App", "App.csproj"), "-nologo", "-noAutoResponse", "-t:Restore", $"-Property:{given}", $"-RestoreProperty:{given}", "-Property:RestoreRecursive=false", "-RestoreProperty:RestoreRecursive=false", "-getProperty:MSBuildProjectFullPath"], arguments);
    }

    /// <summary>
    /// Where the graph's own restore takes a project's packages from, where the repository names no NuGet configuration, is
    /// the folder that restore keeps them in, as NuGet itself names it in the dependency graph the project's build gives as
    /// its readiness is asked - read where the restore reads it, in the environment its build tool is started in: NuGet's
    /// default, else the user's configuration's folder, else <c>NUGET_PACKAGES</c> of that environment, else the project's
    /// <c>RestorePackagesPath</c>, each over the one before. Where the build tool writes no such graph, no restore is run, and
    /// why is the project's doubt.
    /// </summary>
    [Fact]
    public async Task WhereTheGraphsRestoreTakesPackagesFrom_IsTheFolderItsRestoreKeepsThemIn_AsNuGetReadsIt()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var project = temp.Combine("App", "App.csproj");
        _ = CSharpTrees.Write(temp, ("App/App.csproj", new MsbuildProject { Imports = ["packages.props"] }.Text), ("App/packages.props", "<Project />\n"), ("App/Shop.cs", "namespace Shop;\npublic class Pages { }\n"));
        var entry = new CSharpPreparation(CSharpTrees.Files, new CSharpProjects(build, CSharpTrees.Files, TestHost.System, []));

        Assert.Equal(Source(build.DefaultPackages), await GivenAsync());

        build.UserPackages = temp.Combine("user");

        Assert.Equal(Source(temp.Combine("user")), await GivenAsync());

        build.Variables["NUGET_PACKAGES"] = temp.Combine("variable");

        Assert.Equal(Source(temp.Combine("variable")), await GivenAsync());

        File.WriteAllText(temp.Combine("App", "packages.props"), $"<Project>\n  <PropertyGroup>\n    <RestorePackagesPath>{temp.Combine("project")}</RestorePackagesPath>\n  </PropertyGroup>\n</Project>\n");

        Assert.Equal(Source(temp.Combine("project")), await GivenAsync());

        build.Fail(project, MsbuildStep.RestoreGraph, "error NU1105: Unable to read project information");
        build.Started.Clear();
        var unprepared = await new ResolverPreparation(build).PrepareAsync(entry, project, temp.Path, TestContext.Current.CancellationToken);

        // Nothing ran, so nothing failed: the doubt says the restore as far as it is told, where it would run, and why it was not.
        Assert.StartsWith($"'dotnet msbuild App.csproj -nologo -noAutoResponse -t:Restore -Property:RestoreRecursive=false -RestoreProperty:RestoreRecursive=false -getProperty:MSBuildProjectFullPath' in '{temp.Combine("App")}' was not run: the folder its restore keeps its packages in, which it would restore from alone, cannot be told: its build tool did not write the dependency graph its restore restores from: ", Assert.IsType<ResolverPrepared.Unrun>(unprepared).Doubt, StringComparison.Ordinal);
        Assert.DoesNotContain(build.Started, request => MsbuildDouble.Verb(request) == "restore");

        // The source a restore of the folder is given, as the graph's restore gives it.
        static string Source(string folder) => $"-Property:RestoreSources={MSBuildArguments.Switched(folder)}";

        // The source the graph's restore of the project would be given now, its readiness asked first as a preparation asks it.
        async Task<string> GivenAsync()
        {
            Assert.False(await entry.IsReadyAsync(project, TestContext.Current.CancellationToken));

            var told = Assert.IsType<ResolverCommand.Told>(await entry.PrepareAsync(project, temp.Path, TestContext.Current.CancellationToken));

            return Assert.Single(told.Arguments, argument => argument.StartsWith("-Property:RestoreSources=", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Projects in a chain, each compiling its own file and the next one's: a move of the last file that shows nothing new binds it again
    /// alone, though the project before compiles it too; and a move of every file binds
    /// each again, each project and each file gone through once - work linear in them, never a pass over every file for each.
    /// </summary>
    [Fact]
    public async Task BindingAgainProjectsThatShareFilesInAChain_IsLinearInThem()
    {
        var measured = new Dictionary<int, long>();

        foreach (var size in new[] { 3, 6, 9 })
        {
            using var temp = new TempDirectory();
            var names = Enumerable.Range(0, size).Select(at => $"p{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}").ToList();
            using var tree = new Tree(temp, [.. names.Select((name, at) => Project(name, Chained(name), shared: at + 1 < size ? [$"{names[at + 1]}/{names[at + 1]}.cs"] : []))]);
            var first = await tree.BindAsync();

            tree.Edit($"{names[^1]}/{names[^1]}.cs", Chained(names[^1]) + "// moved\n");
            var again = await tree.BindAsync();

            Assert.Equal(
                names.Skip(size - 1).Select(name => $"{name}/{name}.cs"),
                names.Select(name => $"{name}/{name}.cs").Where(file => !ReferenceEquals(first[file].Extract, again[file].Extract)));

            foreach (var name in names)
            {
                tree.Edit($"{name}/{name}.cs", Chained(name) + "// moved again\n");
            }

            IReadOnlyDictionary<string, CodeGraphBoundFile>? whole = null;
            measured[size] = await Work.CountedAsync(async () => whole = await tree.BindAsync());

            Assert.All(again, file => Assert.NotSame(file.Value.Extract, whole![file.Key].Extract));
        }

        LinearWork.Grows(size => measured[size], 3, "binding a chain of projects again");
    }

    /// <summary>
    /// An index the revision before the lack was kept left, the files of a project that does not compile bound to nothing with no word of a lack: a bind by
    /// a change of another project reads none of that index, so those files are bound again, each saying its lack. Red where the resolver's
    /// revision stays that one's.
    /// </summary>
    [Fact]
    public async Task AnIndexOfTheRevisionBeforeTheLack_IsNotTakenOn_SoAFileOfAProjectNotCompiledSaysItsLack()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.Fail(temp.Combine("App", "App.csproj"), MsbuildStep.CommandLine, "App.csproj : error MSB4057: no such target.");
        var lack = (await tree.BindAsync())["App/App.cs"].Extract.Lack;
        Assert.Equal("App/App.csproj", lack?.Project);

        var index = CSharpResolver.IndexFile(temp.Combine("resolved"));
        File.WriteAllText(index, System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(index), "(\"revision\"\\s*:\\s*)\\d+", "${1}13", System.Text.RegularExpressions.RegexOptions.IgnoreCase));
        Assert.Equal(13, tree.IndexElsewhere().Revision);
        tree.Unlack("App/App.cs");
        tree.Restart();
        tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "\n");

        var bound = await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" });

        Assert.Equal(lack, bound["App/App.cs"].Extract.Lack);
    }

    /// <summary>
    /// What a file is told of its units is what the place's last bind published - a value no later sync moves - never the
    /// index a sync by a change holds and edits in place, nor, where this process published one, the index on disk: after a
    /// judgement by a change that took out what the process held, no bind following - the graph's tree then the one that bind
    /// bound, the change put back - a file is told the units the last bind told, though the index on disk no longer reads, and
    /// nothing is said of it. Red where the units are read of what the process holds of its bind, else of the disk.
    /// </summary>
    [Fact]
    public async Task AFilesUnits_AreThoseTheLastBindPublished_ThoughAJudgementTookOutWhatTheProcessHeld()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var place = temp.Combine("resolved");
        var before = (await tree.UnitsOfAsync())("App/App.cs");
        var text = tree.Text("App/App.cs");
        tree.Edit("App/App.cs", text + "\n");
        _ = await tree.MovedAsync(new HashSet<string>(StringComparer.Ordinal) { "App/App.cs" });
        File.WriteAllText(CSharpResolver.IndexFile(place), "not an index\n");
        tree.Edit("App/App.cs", text);

        // The premise: the units were told, and the judgement took out what the process held of its bind.
        Assert.NotEmpty(before.Names);
        Assert.NotNull(before.Sees);
        Assert.False(tree.Resolver.Holds(place));

        var after = (await tree.UnitsOfAsync())("App/App.cs");

        Assert.Equal(before.Names, after.Names);
        Assert.Equal(before.Sees, after.Sees);
        Assert.Null(after.Untold);
        Assert.DoesNotContain(CSharpResolver.IndexFile(place), tree.Said, StringComparison.Ordinal);
    }

    /// <summary>
    /// Two projects whose builds compile one assembly name: a file each holds is told the unit its own bind names what it
    /// declares under - the assembly's name with its project's path - and sees that unit, as the records' builds say; a file
    /// added beside one is told that project's unit too, never the bare name no bind names anything under, so a side of a
    /// change read there is named as the graph names its node.
    /// </summary>
    [Fact]
    public async Task TwoProjectsOfOneAssemblyName_TellEachFileTheUnitItsBindNamesItUnder_HeldOrAdded()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Api", Chained("One")) with { Folder = "One" }, Project("Api", Chained("Two")) with { Folder = "Two" }]);
        await tree.BindAsync();
        var units = await tree.UnitsOfAsync();
        var one = CSharpIds.Unit("Api", "One/Api.csproj");
        var two = CSharpIds.Unit("Api", "Two/Api.csproj");

        var held = units("One/Api.cs");
        var other = units("Two/Api.cs");
        var added = units("One/Added.cs");

        Assert.Equal([one], held.Names);
        Assert.Equal([one], held.Sees);
        Assert.Equal([two], other.Names);
        Assert.Equal([two], other.Sees);
        Assert.Equal([one], added.Names);
        Assert.Equal([one], added.Sees);
        Assert.Null(added.Untold);
    }

    /// <summary>
    /// A project whose build's command line its compiler's parser does not read tells no unit, whatever name the line gives -
    /// so what a project that references its output sees is untold: a name the referring file writes is a
    /// doubt, never bound to the declarations of another project that builds an assembly of the name the unread one would.
    /// So it is whether that compiler is the tree's or another SDK's (<paramref name="elsewhere"/>), whose refusal the tree's
    /// own reading of the line does not hold.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AReferenceToWhatABuildThatTellsNoUnitWrites_LeavesWhatTheReferrerSeesUntold_NeverAnotherProjectsUnitOfThatName(bool elsewhere)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Shared", Chained("Shared")) with { LangVersion = "bogus" }, Project("Shared", Chained("Other")) with { Folder = "Other" }, Project("App", Chained("App"), references: ["Shared"])], compilers: elsewhere);

        if (elsewhere)
        {
            tree.Build.RunsSdk(temp.Combine("Shared", "Shared.csproj"), "18.8.8");
        }

        await tree.BindAsync();
        var units = await tree.UnitsOfAsync();
        var other = CSharpIds.Unit("Shared", null);

        var app = units("App/App.cs");
        var told = units("Other/Shared.cs");

        Assert.Equal([CSharpIds.Unit("App", null)], app.Names);
        Assert.Null(app.Sees);
        Assert.Null(app.Untold);
        // The other project is the one build of the name that tells it, so its unit is the bare name the unread one's would be.
        Assert.Equal([other], told.Names);
        Assert.Equal([other], told.Sees);
    }

    /// <summary>
    /// A file added at the foot of a chain of projects, each in the folder of the one before it: it is told the assembly of
    /// each, the nearest first, and sees each of them - told in one walk up its folders, each folder and each project there
    /// looked at once: work linear in them, never a walk from the file for each project above it.
    /// </summary>
    [Fact]
    public async Task AFileAddedBelowAChainOfProjectsEachInTheFolderOfTheOneBefore_IsToldItsUnitsInOneWalkUpItsFolders()
    {
        var measured = new Dictionary<int, long>();

        foreach (var size in new[] { 3, 6, 9 })
        {
            using var temp = new TempDirectory();
            var names = Enumerable.Range(0, size).Select(at => $"p{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}").ToList();
            var folders = names.Select((_, at) => string.Join('/', Enumerable.Range(0, at + 1).Select(level => $"f{level}"))).ToList();
            using var tree = new Tree(temp, [.. names.Select((name, at) => Project(name, Chained(name)) with { Folder = folders[at] })]);
            await tree.BindAsync();

            var units = await tree.UnitsOfAsync();
            var added = $"{folders[^1]}/Added.cs";
            // The records are read once, as the first file asks: what each file asks after it is the walk alone.
            _ = units(added);
            CodeGraphUnits? told = null;
            measured[size] = Work.Counted(() => told = units(added));

            Assert.Equal([.. Enumerable.Reverse(names)], told!.Names);
            Assert.Equal(names, told.Sees);
            Assert.Null(told.Untold);
        }

        LinearWork.Grows(size => measured[size], 3, "telling a file's units up a chain of projects");
    }

    /// <summary>
    /// A file taken out that a project no sync could read may have taken in by any file of the tree that projects import: each such file is read once for all those projects, and the file is untold, naming the first.
    /// </summary>
    [Fact]
    public async Task AFileTakenOutOfATreeOfUnreadProjects_IsUntold_EachImportedFileReadOnceForAllOfThem()
    {
        using var temp = new TempDirectory();
        using var place = new TempDirectory();
        const string Taking = "<Project><ItemGroup><Compile Include=\"$(MSBuildThisFileDirectory)../shared/*.cs\" /></ItemGroup></Project>\n";
        List<(string Path, string Text)> files =
        [
            .. Enumerable.Range(0, 5).Select(at => ($"P{at}/P{at}.csproj", new MsbuildProject().Text)),
            .. Enumerable.Range(0, 3).Select(at => ($"common/I{at}.props", at == 2 ? Taking : "<Project />\n")),
        ];
        var entries = CSharpTrees.Write(temp, files);

        foreach (var (path, _) in files)
        {
            entries[path] = entries[path] with { Language = path.EndsWith(".csproj", StringComparison.Ordinal) ? MsbuildExtractor.Name : "xml" };
        }

        var read = new List<string>();
        var texts = files.ToDictionary(file => file.Path, file => file.Text, StringComparer.Ordinal);
        FileExtract? Held(string path)
        {
            if (!texts.TryGetValue(path, out var text))
            {
                return null;
            }

            read.Add(path);
            return path.EndsWith(".csproj", StringComparison.Ordinal) ? new MsbuildExtractor().Extract(new CodeFileInput(path, text)) : new XmlExtractor().Extract(new CodeFileInput(path, text));
        }

        var gone = new HashSet<string>(StringComparer.Ordinal) { "shared/Clock.cs" };
        var resolver = new CSharpResolver(NSubstitute.Substitute.For<IProcessRunner>(), CSharpTrees.Files, new HarnessFactory().OrchestrationStore, TestHost.System, []);
        var units = await resolver.UnitsOfAsync(new CodeGraphTree(temp.Path, place.Path, entries) { TakenOut = gone }, Held, gone, TestContext.Current.CancellationToken);

        Assert.Equal("the project 'P0/P0.csproj' says it takes it in, and what its build compiles is not known: no sync could read it", units("shared/Clock.cs").Untold);
        Assert.Equal(files.Select(file => file.Path).Order(StringComparer.Ordinal), read.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// Projects none of which the build tool reads - each project file no project the build tool can load - each with a file:
    /// each file is unbound with its project's why, the build tool's own words, found in work linear in them.
    /// </summary>
    [Fact]
    public async Task FilesOfProjectsTheBuildToolDoesNotRead_AreUnboundWithTheirProjectsWhy_InWorkLinearInThem()
    {
        var measured = new Dictionary<int, long>();

        foreach (var size in new[] { 3, 6, 9 })
        {
            using var temp = new TempDirectory();
            var names = Enumerable.Range(0, size).Select(at => $"p{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}").ToList();
            using var tree = new Tree(temp, [.. names.Select(name => Project(name, Chained(name)))], loads: false);
            IReadOnlyDictionary<string, CodeGraphBoundFile>? bound = null;

            measured[size] = await Work.CountedAsync(async () => bound = await tree.BindAsync());

            Assert.All(names, name =>
            {
                Assert.Equal(
                    new ExtractDynamic(1, $"its project '{name}/{name}.csproj' is not compiled: the build tool reads no properties of it: {name}/{name}.csproj(1,1): error MSB4025: The project file could not be loaded. Data at the root level is invalid. Line 1, position 1.", CodeGraphResolverMarks.Unbound),
                    bound![$"{name}/{name}.cs"].Extract.Dynamic[0]);
            });
        }

        LinearWork.Grows(size => measured[size], 3, "binding files no build compiles");
    }

    /// <summary>The text of a chained project's own file: a type of its name's namespace.</summary>
    private static string Chained(string name) => $"namespace {name};\npublic static class Step {{ public static int Go() => Next(); private static int Next() => 1; }}\n";

    /// <summary>The text of a project's own file that gives what <paramref name="value"/> does: a type of its name's namespace.</summary>
    private static string Stepping(string name, string value) => $"namespace {name};\npublic static class Step {{ public static int Go() => {value}; }}\n";

    /// <summary>A project of one file, <c>name/name.cs</c>, compiling <paramref name="shared"/> too, referencing <paramref name="references"/>, <paramref name="assemblies"/> and <paramref name="packages"/>, running the output of <paramref name="generators"/> as analyzers and giving its analyzers <paramref name="additional"/> to read.</summary>
    private static Spec Project(string name, string text, IReadOnlyList<string>? shared = null, IReadOnlyList<string>? references = null, IReadOnlyList<string>? assemblies = null, IReadOnlyList<string>? generators = null, IReadOnlyList<string>? additional = null, IReadOnlyList<string>? packages = null)
        => new(name, text, shared ?? [], references ?? []) { Assemblies = assemblies ?? [], Generators = generators ?? [], Additional = additional ?? [], Packages = packages ?? [] };

    /// <summary>
    /// The project record <paramref name="text"/> holds, written again whole, without what the sync that made it prepared of
    /// it (<see cref="CSharpProjectRecord.Prepared"/>): the restore its first sync ran is that sync's, and a record made again
    /// by a later sync that restored nothing says none - the rest of the record is what a record made again must hold alike.
    /// </summary>
    private static string Unprepared(string text)
    {
        var record = JsonNode.Parse(text)!.AsObject();
        record.Remove(JsonStateFile.MemberName(nameof(CSharpProjectRecord.Prepared)));
        return record.ToJsonString();
    }

    /// <summary>Each project the build tool was asked of since its <paramref name="from"/>th start, by its full path, in order.</summary>
    private static IReadOnlyList<string> Asked(Tree tree, int from)
        => [.. tree.Build.Started.Skip(from).Where(request => MsbuildDouble.Verb(request) == "msbuild").Select(request => MsbuildDouble.Given(request)[1]).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>
    /// Each command started since the <paramref name="from"/>th, in order: its verb, and what it is of - the project the build
    /// tool was asked of, the folder of the project whose generators the build's compiler ran for (<c>exec</c>).
    /// </summary>
    private static IReadOnlyList<(string Verb, string? Of)> Started(Tree tree, int from)
        => [.. tree.Build.Started.Skip(from).Select(request => (MsbuildDouble.Verb(request), MsbuildDouble.Verb(request) == "exec" ? request.WorkingDirectory : MsbuildDouble.Given(request)[1]))];


    /// <summary>The targets of the reference from <paramref name="from"/> by the name <paramref name="name"/> in <paramref name="extract"/>.</summary>
    private static IReadOnlyList<string> Targets(FileExtract extract, string from, string name)
        => extract.References.Single(reference => reference.From.Whole() == from && reference.Name == name).Targets!;

    /// <summary>A project of a tree: its name, which names its folder, its project file and its one file; the files of others it compiles too, by their paths from the tree's root; the projects it references, by their names.</summary>
    private sealed record Spec(string Name, string Text, IReadOnlyList<string> Shared, IReadOnlyList<string> References)
    {
        /// <summary>Its folder, by its path from the tree's root, where it is not its name's.</summary>
        public string? Folder { get; init; }

        /// <summary>The assemblies it references by their full paths.</summary>
        public IReadOnlyList<string> Assemblies { get; init; } = [];

        /// <summary>The projects whose output it runs as an analyzer, by their names.</summary>
        public IReadOnlyList<string> Generators { get; init; } = [];

        /// <summary>The files its analyzers are given to read, by their paths from the tree's root.</summary>
        public IReadOnlyList<string> Additional { get; init; } = [];

        /// <summary>The packages it references.</summary>
        public IReadOnlyList<string> Packages { get; init; } = [];

        /// <summary>The files its build embeds (<c>EmbeddedResource</c>), by their paths from the tree's root or whole.</summary>
        public IReadOnlyList<string> Embedded { get; init; } = [];

        /// <summary>The protocol buffers files a step of its build compiles to sources (<c>Protobuf</c>), by their paths from the tree's root.</summary>
        public IReadOnlyList<string> Protos { get; init; } = [];

        /// <summary>Its artifacts' folder, by its path from the tree's root, where its builds write under one; null where they write beside it.</summary>
        public string? Artifacts { get; init; }

        /// <summary>The folder its builds write their assembly to, by its path from its own folder, where it names one; null where its build chooses.</summary>
        public string? OutDir { get; init; }

        /// <summary>The C# it is compiled in (<c>LangVersion</c>), as written; its framework's default where null.</summary>
        public string? LangVersion { get; init; }
    }

    /// <summary>Whether <paramref name="request"/> asks a preprocessed project, which lists a framework's item types.</summary>
    private static bool Preprocesses(ProcessRequest request) => request.Arguments.Any(argument => argument.StartsWith("-pp:", StringComparison.Ordinal));

    /// <summary>Whether <paramref name="request"/> is a restore.</summary>
    private static bool Restores(ProcessRequest request) => MsbuildDouble.Verb(request) == "restore";

    /// <summary>Whether <paramref name="request"/> writes the dependency graph a restore restores from, as whether a project is ready is asked.</summary>
    private static bool Readies(ProcessRequest request) => request.Arguments.Contains("-t:GenerateRestoreGraphFile");

    /// <summary>Whether <paramref name="request"/> asks a framework's design-time build.</summary>
    private static bool Compiles(ProcessRequest request) => request.Arguments.Contains("-t:Compile");

    /// <summary>How many design-time builds of the project at <paramref name="project"/> the build tool of <paramref name="tree"/> was asked since its <paramref name="before"/>th run.</summary>
    private static int DesignTimeBuilds(Tree tree, int before, string project)
        => tree.Build.Started.Skip(before).Count(request => MsbuildDouble.Given(request) is ["msbuild", var path, ..] && string.Equals(Path.GetFullPath(path), Path.GetFullPath(project), StringComparison.Ordinal) && Compiles(request));

    /// <summary>Whether <paramref name="request"/> asks the plain project of calls of the machine.</summary>
    private static bool Machines(ProcessRequest request) => request.Arguments.Count == 7 && request.Arguments[5] == "-noAutoResponse" && MsbuildDouble.Given(request)[6].StartsWith('@');

    /// <summary>Whether <paramref name="request"/> asks the copy of a project's property pass.</summary>
    private static bool Passes(ProcessRequest request) => request.Arguments.Count > 6 && request.Arguments[^1].StartsWith('@') && !Compiles(request);

    /// <summary>A file system that finds no compiler's own assembly where any SDK holds one.</summary>
    private sealed class WithoutCompilers(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        public override bool FileExists(string asked) => !IsCompiler(asked) && base.FileExists(asked);

        public override PathKind KindOf(string asked) => IsCompiler(asked) ? PathKind.None : base.KindOf(asked);

        private static bool IsCompiler(string asked) => Path.GetFileName(asked) == CSharpCompilers.CompilerAssemblies[0] + ".dll";
    }

    /// <summary>
    /// A tree of C# projects on disk - each project file one the build tool loads where <c>loads</c>, text it cannot load
    /// otherwise - the build tool's double, and C#'s resolver over them on it, reading through a file system that keeps each
    /// C# source it opens: each bind settles the entries' tags and what the graph holds, as a sync does.
    /// </summary>
    private sealed class Tree : IDisposable
    {
        private readonly TempDirectory _temp;
        private string _root;
        private readonly Dictionary<string, CodeGraphFileEntry> _entries = new(StringComparer.Ordinal);
        private readonly Dictionary<string, FileExtract> _held = new(StringComparer.Ordinal);

        /// <summary>The extract of each project file as the last bind left it, what its own code reaches in it: one of a project read anew holds none.</summary>
        private readonly Dictionary<string, FileExtract> _projects = new(StringComparer.Ordinal);
        private readonly Func<string, string, string, RegistryRead>? _registry;
        private CodeGraphResolvers _resolvers;

        /// <summary>The files each language's resolver binds, kept as the tree's maker keeps them, changed by each write alone.</summary>
        private CodeGraphLinkedFiles _linked = CodeGraphLinkedFiles.None;

        /// <summary>Each file's entry as the last bind left them: the entries a change told a bind is of (<see cref="CodeGraphTree.Since"/>).</summary>
        private Dictionary<string, CodeGraphFileEntry> _since = new(StringComparer.Ordinal);

        /// <summary>The digest of the entries the last bind left, as the tree's maker keeps it (<see cref="CodeGraphTree.SinceDigest"/>).</summary>
        private string _sinceDigest = CodeGraphLinkedFiles.None.DigestFor(CSharpResolver.Bindings);

        private readonly bool _loads;

        public Tree(TempDirectory temp, IReadOnlyList<Spec> projects, bool loads = true, string? root = null, Func<string, string, string, RegistryRead>? registry = null, bool compilers = false)
        {
            _temp = temp;
            _compilers = compilers;
            _root = root is null ? temp.Path : temp.Combine(root);
            _loads = loads;

            foreach (var project in projects)
            {
                Add(project);
            }

            _registry = registry;
            _resolvers = Resolving();
        }

        /// <summary>Whether each project is bound by the compiler of the SDK its own build runs (<see cref="MsbuildDouble.RunsSdk"/>), the tree's being the build tool's double's; the compiler the tool ships with binds every one where not.</summary>
        private readonly bool _compilers;

        /// <summary>Whether a process begun now finds the assembly of each SDK's compiler gone as it loads one (<see cref="CSharpCompilers"/>), though what reads each project's key finds it.</summary>
        public bool CompilersGone { get; set; }

        /// <summary>The resolver of a process begun now over the tree's store.</summary>
        private CodeGraphResolvers Resolving() => new(
            [_compilers
                ? new CSharpResolver(Build, Files, Store, TestHost.System, [], _registry, CSharpBinding.Of(MsbuildDouble.SdkVersion, Path.GetDirectoryName(Build.Compiler)!)) { Compilers = new CSharpCompilers(Build, CompilersGone ? new WithoutCompilers(Files) : Files, TestHost.System) }
                : new CSharpResolver(Build, Files, Store, TestHost.System, [], _registry)],
            Build);

        /// <summary>Each file nothing bound, with why.</summary>
        public IEnumerable<string> Unbound()
            => _held.SelectMany(file => file.Value.Dynamic.Where(mark => mark.Kind == CodeGraphResolverMarks.Unbound).Select(mark => $"{file.Key}: {mark.Why}")).Order(StringComparer.Ordinal);

        /// <summary>The text of each file the resolver keeps of the tree now, by its path from the place it keeps them in.</summary>
        public IReadOnlyDictionary<string, string> Kept()
            => Directory.EnumerateFiles(_temp.Combine("resolved"), "*", SearchOption.AllDirectories).Where(file => Path.GetExtension(file) is not (".dll" or ".pdb"))
                .ToDictionary(file => PathContainment.Forward(Path.GetRelativePath(_temp.Combine("resolved"), file)), File.ReadAllText, StringComparer.Ordinal);

        /// <summary>The resolver the tree is bound by now.</summary>
        public CSharpResolver Resolver => (CSharpResolver)_resolvers.All[0];

        /// <summary>The resolver begun again over the same store, as a process begun again meets the tree: holding nothing of its last bind.</summary>
        public void Restart() => _resolvers = Resolving();

        /// <summary>
        /// Moves the tree, every file of it, to <paramref name="root"/> under the temporary folder, as a tree copied elsewhere is:
        /// what the resolver keeps of it stays where it was, and its entries read as they did.
        /// </summary>
        public void MoveTo(string root)
        {
            var moved = _temp.Combine(root);
            Directory.Move(_root, moved);
            _root = moved;
        }

        /// <summary>Takes the lack off the extract the graph holds of the file at <paramref name="path"/>, its tag another than this build's, as a build that kept none left both.</summary>
        public void Unlack(string path)
        {
            _held[path] = _held[path] with { Lack = null };
            Entry(path, _entries[path] with { Settings = _entries[path].Settings + "13" });
            _since = new Dictionary<string, CodeGraphFileEntry>(_entries, StringComparer.Ordinal);
            _sinceDigest = _linked.DigestFor(CSharpResolver.Bindings);
        }

        /// <summary>The tree as an agent's at <paramref name="root"/> holds it, made from this one, the main checkout's at <paramref name="main"/>; the file at <paramref name="edited"/>, where one is named, of another blob.</summary>
        public CodeGraphTree ViewAt(string root, string main, string place, bool madeFrom, string? edited)
        {
            var entries = new Dictionary<string, CodeGraphFileEntry>(_entries, StringComparer.Ordinal);

            if (edited is not null)
            {
                entries[edited] = entries[edited] with { Blob = new string('e', 40) };
            }

            return new(root, place, entries) { MadeFrom = madeFrom ? new(_temp.Combine("resolved"), Stays: true) : null, Main = main };
        }

        /// <summary>Takes out each project's record the resolver keeps of the tree, as its last bind left them, the tree's index kept.</summary>
        public void ForgetRecords() => Directory.Delete(_temp.Combine("resolved", "projects"), recursive: true);

        private readonly HarnessFactory _factory = new();

        /// <summary>The store the resolver keeps its records and the tree's index in.</summary>
        public OrchestrationStore Store => _factory.OrchestrationStore;

        /// <summary>What the store said as the resolver read its records: each record there that does not read told, naming it.</summary>
        public string Said => _factory.StandardError.ToString();

        /// <summary>How many distinct inputs outside the tree the tree's index stamps (<see cref="CSharpTreeIndex.Stamps"/>), as the last bind kept it.</summary>
        public int Stamped() => Index().Stamps.Count;

        /// <summary>The tree's index as the last bind left it on disk (<see cref="CSharpTreeIndex"/>).</summary>
        public CSharpTreeIndex Index() => IndexIn(Store);

        /// <summary>
        /// The tree's index as the last bind left it on disk, read as another process reads it: through a store of its own, so
        /// nothing this one's store left or read of it moves (<see cref="OrchestrationStore.GraphResolvedStanding"/>).
        /// </summary>
        public CSharpTreeIndex IndexElsewhere() => IndexIn(StoreElsewhere());

        /// <summary>A store of another process's over the same records: nothing this one's store left or read of them held.</summary>
        public OrchestrationStore StoreElsewhere() => new(_factory.FileSystem, _factory.Output);

        /// <summary>The tree's index on disk, read through <paramref name="store"/>.</summary>
        private CSharpTreeIndex IndexIn(OrchestrationStore store)
        {
            var place = _temp.Combine("resolved");
            return store.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(CSharpResolver.IndexFile(place), CSharpResolver.IndexJournal(place), CSharpTreeIndex.What, out _)!;
        }

        /// <summary>Writes the project file and the one file of <paramref name="project"/>, their entries with them.</summary>
        public void Add(Spec project)
        {
            var folder = project.Folder ?? project.Name;
            var root = string.Concat(folder.Split('/').Select(_ => "../"));
            var spec = new MsbuildProject
            {
                BuildWrites = false,
                Included = [.. project.Shared.Select(shared => $"{root}{shared}")],
                References = [.. project.References.Select(reference => $"{root}{reference}/{reference}.csproj")],
                Generators = [.. project.Generators.Select(generator => $"{root}{generator}/{generator}.csproj")],
                Assemblies = project.Assemblies,
                Additional = [.. project.Additional.Select(file => $"{root}{file}")],
                Packages = project.Packages,
                Embedded = [.. project.Embedded.Select(file => Path.IsPathRooted(file) ? file : $"{root}{file}")],
                Protos = [.. project.Protos.Select(file => $"{root}{file}")],
                Artifacts = project.Artifacts is { } artifacts ? $"{root}{artifacts}" : null,
                OutDir = project.OutDir,
                LangVersion = project.LangVersion,
            };
            Write($"{folder}/{project.Name}.csproj", _loads ? spec.Text : "not a project\n", source: false);
            Write($"{folder}/{project.Name}.cs", project.Text, source: true);
        }

        /// <summary>The build tool's double.</summary>
        public MsbuildDouble Build { get; } = new();

        /// <summary>The file system the resolver reads through.</summary>
        public ReadKeeping Files { get; } = new(new PhysicalFileSystem(FilePermissionsFactory.Create()));

        /// <summary>Binds the tree as a sync does, from what the graph holds of it, and settles what it bound.</summary>
        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync() => BindAsync(Preparation());

        /// <summary>Binds the tree as a sync by paths does, told <paramref name="changed"/> as its change, and settles what it bound.</summary>
        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(IReadOnlySet<string> changed) => BindAsync(Preparation(), changed: changed);

        /// <summary>
        /// A sync's preparation, which keeps what the resolver judged of the tree (<see cref="ResolverPreparation.JudgedAsync"/>),
        /// running in an environment that holds no secret-shaped name (<see cref="CSharpTrees.RowEnvironment"/>).
        /// </summary>
        public ResolverPreparation Preparation() => new(Build, CSharpTrees.RowEnvironment());

        /// <summary>
        /// Binds the tree as a sync does under <paramref name="preparation"/>, from what the graph holds of it, the resolver
        /// keeping what it asks at <paramref name="place"/> under the tree's folder - told <paramref name="changed"/> as its change,
        /// where it is given - and settles what it bound.
        /// </summary>
        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(ResolverPreparation preparation, string place = "resolved", IReadOnlySet<string>? changed = null)
            => BindAsync(_resolvers, preparation, place, changed);

        /// <summary>
        /// Binds the tree as another process's sync does - told <paramref name="changed"/> as its change, of the entries this
        /// one's last bind left, where it is given: a resolver of its own over a store of its own - the same records on disk,
        /// nothing this one's store left or read of them held - and the same build tool, holding nothing of this one's, which is
        /// kept as it is. It binds the tree's entries as they stand when it is asked, and settles nothing of this process's: what
        /// this one's graph holds, and the entries its next change is of, are its own last bind's still.
        /// </summary>
        public Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindElsewhereAsync(IReadOnlySet<string>? changed = null)
        {
            var elsewhere = new CodeGraphResolvers([new CSharpResolver(Build, Files, StoreElsewhere(), TestHost.System, [], _registry)], Build);
            return BindAsync(elsewhere, elsewhere.Preparation(), "resolved", changed, settles: false);
        }

        /// <summary>
        /// Binds the tree through <paramref name="resolvers"/> as a sync does under <paramref name="preparation"/>
        /// (<see cref="BindAsync(ResolverPreparation, string, IReadOnlySet{string}?)"/>), settling what it bound where
        /// <paramref name="settles"/> - this process's own sync - else from a copy of the entries and of what the graph holds, as
        /// they stand when it is asked.
        /// </summary>
        private async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> BindAsync(CodeGraphResolvers resolvers, ResolverPreparation preparation, string place, IReadOnlySet<string>? changed, bool settles = true)
        {
            var (entries, held) = settles ? (_entries, _held) : (new Dictionary<string, CodeGraphFileEntry>(_entries, StringComparer.Ordinal), new Dictionary<string, FileExtract>(_held, StringComparer.Ordinal));
            var tree = new CodeGraphTree(_root, _temp.Combine(place), entries) { LinkedFiles = _linked, Before = new CodeGraphBefore(_since, path => held.GetValueOrDefault(path)) };
            var binding = await resolvers.BindAsync(resolvers.All[0], changed is null ? tree : tree.Following(resolvers.All[0].Languages, changed, _since, _sinceDigest), Asked, preparation, TestContext.Current.CancellationToken);
            KeepWholes(preparation);

            if (binding.Whole is { } why)
            {
                Wholes.Add(("bound", why));
            }

            if (settles)
            {
                Settle(binding);
            }

            return binding.Files;

            FileExtract? Asked(string path)
            {
                Extracts.Add(path);
                return held.GetValueOrDefault(path) ?? Project(path);
            }
        }

        /// <summary>Each path a bind asked the graph's extract of, in the order it did.</summary>
        public List<string> Extracts { get; } = [];

        /// <summary>
        /// Each whole fallback the resolver made though it was told the change, in the order a sync says them: "judged" with
        /// why for a judgement (<see cref="CodeGraphJudgement.Whole"/>), "bound" for a bind (<see cref="CodeGraphBinding.Whole"/>).
        /// </summary>
        public List<(string What, string Why)> Wholes { get; } = [];

        /// <summary>Keeps each judgement <paramref name="preparation"/> made whole, as a sync takes them to say (<see cref="ResolverPreparation.TakeWholes"/>).</summary>
        private void KeepWholes(ResolverPreparation preparation)
        {
            foreach (var (_, why) in preparation.TakeWholes())
            {
                Wholes.Add(("judged", why));
            }
        }

        /// <summary>
        /// Settles the tree as a sync does whose resolver failed as it judged it (<see cref="CodeGraphResolvers.Unbound"/>): each
        /// file the resolver binds bound to nothing with <paramref name="why"/>, its bind never asked.
        /// </summary>
        public IReadOnlyDictionary<string, CodeGraphBoundFile> Unbound(string why)
        {
            var bound = CodeGraphResolvers.Failing(_resolvers.All[0], new CodeGraphTree(_root, _temp.Combine("resolved"), _entries) { LinkedFiles = _linked }, path => _held.GetValueOrDefault(path) ?? Project(path), why);
            Settle(bound);
            return bound.Files;
        }

        /// <summary>Holds what a sync bound of the tree (<paramref name="bound"/>), and the entries it leaves as those the next change is of.</summary>
        private void Settle(CodeGraphBinding bound)
        {
            foreach (var (path, file) in bound.Files)
            {
                Entry(path, _entries[path] with { Settings = file.Tag });
                _held[path] = file.Extract;
            }

            foreach (var (path, project) in bound.Projects)
            {
                Entry(path, _entries[path] with { Settings = CodeGraphReadings.WithBuilt(_entries[path].Settings, project.Tag) });
                _projects[path] = project.Extract;
            }

            _since = new Dictionary<string, CodeGraphFileEntry>(_entries, StringComparer.Ordinal);
            _sinceDigest = _linked.DigestFor(CSharpResolver.Bindings);
        }

        /// <summary>
        /// The extract the graph holds of the file at <paramref name="path"/> as this process's syncs left it: what a bind answered
        /// of it last, or - a file a bind told its change kept, as the graph keeps every file it is not answered - what an
        /// earlier one did; null where none bound it.
        /// </summary>
        public FileExtract? HeldOf(string path) => _held.GetValueOrDefault(path);

        /// <summary>The extract the graph holds of the project file at <paramref name="path"/>, as its implementation read it or as the last bind left it; null of any other file.</summary>
        private FileExtract? Project(string path)
            => path.EndsWith(".csproj", StringComparison.Ordinal) ? _projects.GetValueOrDefault(path) ?? new FileExtract([]) : null;

        /// <summary>What the own code of the project at <paramref name="path"/> reaches, as this process's syncs left it (<see cref="FileExtract.Built"/>).</summary>
        public ExtractBuilt? BuiltOf(string path) => _projects.GetValueOrDefault(path)?.Built;

        /// <summary>
        /// The build units of each file of the tree as a compare tells them (<see cref="ICodeGraphResolver.UnitsOfAsync"/>): from
        /// what the graph holds of it and the records of the tree's last bind, <paramref name="changed"/> the paths a change
        /// touches.
        /// </summary>
        public Task<Func<string, CodeGraphUnits>> UnitsOfAsync(params string[] changed)
            => CodeGraphResolvers.UnitsOfAsync(_resolvers.All[0], new CodeGraphTree(_temp.Path, _temp.Combine("resolved"), _entries) { LinkedFiles = _linked }, path => _held.GetValueOrDefault(path), changed.ToHashSet(StringComparer.Ordinal), path => CodeGraphExtractors.OfThisBuild.LanguagesOf(path, null, null), TestContext.Current.CancellationToken);

        /// <summary>
        /// The project files of the tree, each read by the implementation that claims it, by its path, given the generators the
        /// resolver tells it (<see cref="ICodeGraphResolver.GeneratingAsync"/>) as a first sync tells them, every project, from the
        /// records of the tree's last bind.
        /// </summary>
        public async Task<IReadOnlyDictionary<string, CodeGraphFile>> GeneratingAsync()
        {
            var files = ProjectFiles();
            var told = await CodeGraphResolvers.GeneratingAsync(_resolvers.All[0], new CodeGraphGenerating(new CodeGraphTree(_root, _temp.Combine("resolved"), _entries) { LinkedFiles = _linked }, files, null, []), TestContext.Current.CancellationToken);

            return files.ToDictionary(file => file.Key, file => told.Given.GetValueOrDefault(file.Key) ?? file.Value, StringComparer.Ordinal);
        }

        /// <summary>
        /// What the resolver tells of the generators of the tree's projects (<see cref="ICodeGraphResolver.GeneratingAsync"/>) as a
        /// sync tells them after its bind - or a comparison of the tree, where <paramref name="comparing"/> - from
        /// <paramref name="told"/>, the telling it follows, whole where it is null, no file of the tree changed since it.
        /// </summary>
        public async Task<CSharpGeneratorsTold> TellingAsync(CSharpGeneratorsTold? told, bool comparing = false)
            => Assert.IsType<CSharpGeneratorsTold>(await CodeGraphResolvers.GeneratingAsync(_resolvers.All[0], new CodeGraphGenerating(new CodeGraphTree(_root, _temp.Combine("resolved"), _entries) { LinkedFiles = _linked }, ProjectFiles(), told, []) { Comparing = comparing }, TestContext.Current.CancellationToken));

        /// <summary>
        /// What the resolver tells of the generators of <paramref name="files"/> (<see cref="ICodeGraphResolver.GeneratingAsync"/>) as a
        /// sync told <paramref name="changed"/> as its change tells them after its bind, from <paramref name="told"/>, the telling
        /// it follows - whole where it is null.
        /// </summary>
        public Task<CodeGraphGenerated> TellingAsync(CodeGraphGenerated? told, IReadOnlyDictionary<string, CodeGraphFile> files, IReadOnlyCollection<string> changed)
            => CodeGraphResolvers.GeneratingAsync(_resolvers.All[0], new CodeGraphGenerating(new CodeGraphTree(_root, _temp.Combine("resolved"), _entries) { LinkedFiles = _linked }, files, told, changed), TestContext.Current.CancellationToken);

        /// <summary>The project files of the tree, each read by the implementation that claims it, by its path.</summary>
        public Dictionary<string, CodeGraphFile> ProjectFiles()
            => _entries.Keys.Where(path => path.EndsWith(".csproj", StringComparison.Ordinal)).ToDictionary(
                path => path,
                path =>
                {
                    var reader = CodeGraphExtractors.OfThisBuild.ClaimantsOf(path)[0].Extractor;
                    return new CodeGraphFile(path, reader.Language, reader.Extract(new CodeFileInput(path, Text(path))));
                },
                StringComparer.Ordinal);

        /// <summary>
        /// Whether what the resolver read for the tree moved where no file's entry shows it, as a sync asks before it keeps its
        /// link (<see cref="CodeGraphResolvers.MovedAsync"/>), under a sync's preparation of its own: a judgement that fails is no
        /// answer of these rows.
        /// </summary>
        public Task<bool> MovedAsync() => MovedAsync(Preparation());

        /// <summary>Whether what the resolver read for the tree moved, as a sync asks it under <paramref name="preparation"/>, which keeps the judgement for its bind.</summary>
        public async Task<bool> MovedAsync(ResolverPreparation preparation)
        {
            var (moved, failed) = await CodeGraphResolvers.MovedAsync(_resolvers.All[0], new CodeGraphTree(_root, _temp.Combine("resolved"), _entries) { LinkedFiles = _linked }, preparation, TestContext.Current.CancellationToken);
            Assert.Null(failed);
            return moved;
        }

        /// <summary>
        /// Whether what the resolver read for the tree moved, as a sync by paths told <paramref name="changed"/> as its change
        /// asks it, under <paramref name="preparation"/> - which keeps the judgement for the sync's bind - or a sync's
        /// preparation of its own: the resolver's judgement of what the change reaches alone.
        /// </summary>
        public async Task<bool> MovedAsync(IReadOnlySet<string> changed, ResolverPreparation? preparation = null)
        {
            preparation ??= Preparation();
            var (moved, failed) = await CodeGraphResolvers.MovedAsync(_resolvers.All[0], new CodeGraphTree(_root, _temp.Combine("resolved"), _entries) { LinkedFiles = _linked }.Following(_resolvers.All[0].Languages, changed, _since, _sinceDigest), preparation, TestContext.Current.CancellationToken);
            Assert.Null(failed);
            KeepWholes(preparation);
            return moved;
        }

        /// <summary>
        /// Whether what the resolver read for the tree moved, as a sync told <paramref name="changed"/> as its change asks it
        /// where it names no entries the change is of (<see cref="CodeGraphTree.SinceDigest"/>), under a preparation of its own.
        /// </summary>
        public async Task<bool> MovedUnsincedAsync(IReadOnlySet<string> changed)
        {
            var preparation = Preparation();
            var (moved, failed) = await CodeGraphResolvers.MovedAsync(_resolvers.All[0], new CodeGraphTree(_root, _temp.Combine("resolved"), _entries) { Changed = changed, LinkedFiles = _linked }, preparation, TestContext.Current.CancellationToken);
            Assert.Null(failed);
            KeepWholes(preparation);
            return moved;
        }

        /// <inheritdoc/>
        public void Dispose() => Build.Dispose();

        /// <summary>Writes <paramref name="text"/> to the file at <paramref name="path"/>, its entry's blob moved with it.</summary>
        public void Edit(string path, string text) => Write(path, text, source: true);

        /// <summary>Writes <paramref name="text"/> to the file at <paramref name="path"/>, which is no C# source, its entry listed with its blob.</summary>
        public void Put(string path, string text) => Write(path, text, source: false);

        /// <summary>The tree as its last bind left it bound with <paramref name="texts"/> in place of its files' (<see cref="CodeGraphResolvers.BindVersionAsync"/>): each file bound again, by its path.</summary>
        public async Task<IReadOnlyDictionary<string, FileExtract>> VersionAsync(params (string Path, string Text)[] texts)
            => (await VersionWholeAsync(texts)).Where(file => Project(file.Key) is null).ToDictionary(StringComparer.Ordinal);

        /// <summary>As <see cref="VersionAsync"/>, with the extract of each project file whose own code was bound again, what that code reaches in it (<see cref="FileExtract.Built"/>).</summary>
        public Task<IReadOnlyDictionary<string, FileExtract>> VersionWholeAsync(params (string Path, string Text)[] texts)
        {
            var tree = new CodeGraphTree(_root, _temp.Combine("resolved"), _entries) { LinkedFiles = _linked };
            var side = new Dictionary<string, CodeGraphFileEntry>(_entries, StringComparer.Ordinal);

            // A file the version holds and the tree does not is one of its side's.
            foreach (var (path, text) in texts)
            {
                side.TryAdd(path, new CodeGraphFileEntry(new string('0', 40), CodeFileStates.Parsed, text.Length) { Language = LanguageOf(path), Extract = "x", Lines = CodeText.Of(text).Lines.Count });
            }

            return CodeGraphResolvers.BindVersionAsync(
                Resolver,
                new CodeGraphVersion(tree, tree with { Entries = side, LinkedFiles = null }, texts.ToDictionary(text => text.Path, text => (CodeGraphSideText)new CodeGraphSideText.Whole(text.Text), StringComparer.Ordinal), Held) { Was = path => _held.GetValueOrDefault(path), Saying = Saying },
                TestContext.Current.CancellationToken);

            FileExtract? Held(string path)
            {
                // Asked by several threads at once.
                lock (HeldAsked)
                {
                    HeldAsked.Add(path);
                }

                return _held.GetValueOrDefault(path) ?? Project(path);
            }
        }

        /// <summary>Tells a bind of a version which files' extracts say what it asks (<see cref="CodeGraphVersion.Saying"/>), as a graph's lookups do; null where nothing does.</summary>
        public Func<IReadOnlyCollection<uint>, IReadOnlySet<string>?>? Saying { get; set; }

        /// <summary>The files held whose extract says one of <paramref name="keys"/>.</summary>
        public HashSet<string> HeldSaying(IReadOnlyCollection<uint> keys)
            => _held.Where(file => ExtractBoundTo.Of(file.Value).Any(said => keys.Contains(LinkKeyHash.Bound(said.Kind, said.Text)))).Select(file => file.Key).ToHashSet(StringComparer.Ordinal);

        /// <summary>Each file whose extract a bind of a version asked the graph for, in order, however often: a read of its record, in a graph not held.</summary>
        public List<string> HeldAsked { get; } = [];

        /// <summary>Takes the file at <paramref name="path"/> out of the tree, its entry with it.</summary>
        public void Remove(string path)
        {
            File.Delete(Full(path));
            _linked = _linked.With([(path, _entries[path], null)]);
            _entries.Remove(path);
        }

        /// <summary>Writes <paramref name="text"/> to the C# file at <paramref name="path"/>, generated code the graph keeps out: read by its implementation, and no file the graph links.</summary>
        public void Generated(string path, string text) => Write(path, text, source: true, CodeFileStates.Generated);

        /// <summary>
        /// Keeps the C# file at <paramref name="path"/> out of the graph from now on, its text and its entry's blob as they were:
        /// generated code its implementation read, as <c>generated: exclude</c> turned on leaves it.
        /// </summary>
        public void KeepOut(string path) => Entry(path, _entries[path] with { State = CodeFileStates.Generated });

        /// <summary>The text of the file at <paramref name="path"/>.</summary>
        public string Text(string path) => File.ReadAllText(Full(path));

        /// <summary>Places the build's own compiler where the build tool names it, as an assembly: one the resolver reads by its id.</summary>
        public void Compiles()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Build.Compiler)!);
            File.WriteAllBytes(Build.Compiler, MsbuildDouble.Emit("csc", Other));
        }

        private void Write(string path, string text, bool source, string state = CodeFileStates.Parsed)
        {
            var full = Full(path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, text);
            var blob = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..40];

            Entry(
                path,
                source
                    ? new CodeGraphFileEntry(blob, state, text.Length) { Language = LanguageOf(path), Extract = "x", Lines = CodeText.Of(text).Lines.Count, Settings = _entries.GetValueOrDefault(path)?.Settings }
                    : new CodeGraphFileEntry(blob, CodeFileStates.Listed, text.Length) { Extract = path.EndsWith(".csproj", StringComparison.Ordinal) ? "x" : null });
        }

        /// <summary>The language of the source at <paramref name="path"/>: Razor's of a file Razor compiles, else C#.</summary>
        private static string LanguageOf(string path) => RazorDouble.Is(path) ? RazorExtractor.Name : CSharpExtractor.Name;

        /// <summary>Holds the file at <paramref name="path"/> as one of <paramref name="language"/>, tagged <paramref name="tag"/> by the resolver of that, bound after this one's: what a sync leaves once each ended.</summary>
        public void Answered(string path, string language, string? tag)
        {
            Entry(path, new CodeGraphFileEntry(new string('1', 40), CodeFileStates.Parsed, 1) { Language = language, Extract = "x", Settings = tag });
            _since = new Dictionary<string, CodeGraphFileEntry>(_entries, StringComparer.Ordinal);
            _sinceDigest = _linked.DigestFor(CSharpResolver.Bindings);
        }

        /// <summary>Holds <paramref name="entry"/> as the entry at <paramref name="path"/>, the files each resolver binds changed by it alone.</summary>
        private void Entry(string path, CodeGraphFileEntry entry)
        {
            _linked = _linked.With([(path, _entries.GetValueOrDefault(path), entry)]);
            _entries[path] = entry;
        }

        private string Full(string path) => Path.Combine([_root, .. path.Split('/')]);
    }

    /// <summary>
    /// The file system, keeping the path of each C# source opened to be read, and refusing to open each file it is told cannot be
    /// read; where told so, finding a name its folder holds in another case where the one it passes through does not, and the
    /// other way round - how it compares paths the opposite of the system's own file system.
    /// </summary>
    private sealed class ReadKeeping(IFileSystem inner) : PassThroughFileSystem(inner)
    {
        /// <summary>Whether it finds a name in another case where the file system it passes through does not, and the other way round.</summary>
        public bool FlipsCase { get; set; }

        /// <summary>Each C# source opened, in order.</summary>
        public List<string> Read { get; } = [];

        /// <summary>Each file asked to be opened to be read, by its full path, in order.</summary>
        public List<string> Opens { get; } = [];

        /// <summary>Each file, by its full path, that is there and cannot be read: held by another process.</summary>
        public HashSet<string> Unreadable { get; } = new(StringComparer.Ordinal);

        /// <summary>Each folder, by its full path, that is there and cannot be listed.</summary>
        public HashSet<string> Unlistable { get; } = new(StringComparer.Ordinal);

        /// <summary>What stops the work under way - cancelled, as a stop does - as it is about to make the folder it is given; none where nothing does.</summary>
        public Func<string, bool>? StopsMaking { get; set; }

        public override void CreateDirectory(string path)
        {
            if (StopsMaking?.Invoke(path) == true)
            {
                throw new OperationCanceledException(new CancellationToken(canceled: true));
            }

            base.CreateDirectory(path);
        }

        public override IEnumerable<string> EnumerateFiles(string path, bool recursive)
            => Unlistable.Contains(path) ? throw new IOException("it cannot be listed.") : base.EnumerateFiles(path, recursive);

        public override IEnumerable<string> EnumerateDirectories(string path)
            => Unlistable.Contains(path) ? throw new IOException("it cannot be listed.") : base.EnumerateDirectories(path);

        public override Stream OpenRead(string path)
        {
            Opens.Add(path);

            if (Unreadable.Contains(path))
            {
                throw new IOException("it is held by another process.");
            }

            if (path.EndsWith(".cs", StringComparison.Ordinal))
            {
                Read.Add(path);
            }

            return base.OpenRead(path);
        }

        public override PathKind KindOf(string path)
        {
            var kind = base.KindOf(path);

            if (!FlipsCase || Path.GetDirectoryName(path) is not { Length: > 0 } folder || !base.DirectoryExists(folder))
            {
                return kind;
            }

            var name = Path.GetFileName(path);
            var held = base.EnumerateDirectories(folder).Concat(base.EnumerateFiles(folder, recursive: false)).Select(Path.GetFileName).OfType<string>().ToList();

            // A name its folder holds only in another case: found where the file system it passes through does not, and not where it does.
            return held.Contains(name, StringComparer.Ordinal) || held.FirstOrDefault(other => string.Equals(other, name, StringComparison.OrdinalIgnoreCase)) is not { } spelled
                ? kind
                : kind == PathKind.None ? base.KindOf(Path.Combine(folder, spelled)) : PathKind.None;
        }
    }

    /// <summary>
    /// A project restored as it stands is ready whoever restored it: the graph's own restore - from the repository's
    /// configuration alone, or from the machine's packages alone where it names none - or its build's own, from every
    /// configuration that reads; the dependency graph each wrote is weighed without where it took its packages from
    /// (<see cref="CSharpPreparation.SourceFields"/>), so the graph's own restore runs once, never again at the next ask.
    /// </summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task AProjectRestoredAsItStands_IsReadyWhoeverRestoredIt_TheGraphsOwnRestoreRunOnce(bool configured, bool byTheGraph)
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var project = temp.Combine("App", "App.csproj");
        _ = CSharpTrees.Write(temp, ("App/App.csproj", new MsbuildProject().Text), ("App/Shop.cs", "namespace Shop;\npublic class Pages { }\n"));
        var entry = new CSharpPreparation(CSharpTrees.Files, new CSharpProjects(build, CSharpTrees.Files, TestHost.System), temp.Combine("packages"));

        if (configured)
        {
            File.WriteAllText(temp.Combine("nuget.config"), "<configuration />\n");
        }

        if (!byTheGraph)
        {
            MsbuildDouble.Restored(project);
        }

        var first = await new ResolverPreparation(build).PrepareAsync(entry, project, temp.Path, TestContext.Current.CancellationToken);
        var again = await new ResolverPreparation(build).PrepareAsync(entry, project, temp.Path, TestContext.Current.CancellationToken);
        string[] ran = byTheGraph ? ["msbuild", "restore", "msbuild"] : ["msbuild", "msbuild"];

        Assert.Equal(ran, build.Started.Select(request => MsbuildDouble.Verb(request)));
        Assert.Null(again);

        if (byTheGraph)
        {
            Assert.Contains(configured ? " -Property:RestoreConfigFile=" : " -Property:RestoreSources=", first!.Command, StringComparison.Ordinal);
            Assert.Null(Assert.IsType<ResolverPrepared.Ran>(first).Failed);
        }
        else
        {
            Assert.Null(first);
        }
    }

    /// <summary>
    /// A project whose readiness stands on a file another process holds at every ask - its own <c>dotnet restore</c>, say -
    /// is asked again each time it is prepared, never taken as unchanged: whether the file moved cannot be told, and the
    /// hold's message is the same at both asks, so what the project stands on with the file unread is never equal to
    /// another (<see cref="CSharpPreparation.StandingAsync"/>). Red where an unread standing equals the one before it.
    /// </summary>
    [Fact]
    public async Task AProjectWhoseReadinessFileStaysHeld_IsAskedAgain_NeverTakenAsUnchanged()
    {
        using var temp = new TempDirectory();
        using var build = new MsbuildDouble();
        var project = temp.Combine("App", "App.csproj");
        _ = CSharpTrees.Write(temp, ("App/App.csproj", new MsbuildProject().Text), ("App/Shop.cs", "namespace Shop;\npublic class Pages { }\n"));
        MsbuildDouble.Restored(project);
        var held = new HeldReads(CSharpTrees.Files, project) { Refusals = int.MaxValue };
        var entry = new CSharpPreparation(held, new CSharpProjects(build, CSharpTrees.Files, TestHost.System), temp.Combine("packages"));
        var preparation = new ResolverPreparation(build);

        Assert.Null(await preparation.PrepareAsync(entry, project, temp.Path, TestContext.Current.CancellationToken));
        Assert.Null(await preparation.PrepareAsync(entry, project, temp.Path, TestContext.Current.CancellationToken));

        // Its readiness asked at both: the project file held throughout, the second never answered from the first.
        Assert.Equal(["msbuild", "msbuild"], build.Started.Select(request => MsbuildDouble.Verb(request)));
    }

    /// <summary>
    /// What a sync judged of a tree (<see cref="ResolverPreparation.JudgedAsync"/>) is what its bind takes, for the tree as it was
    /// judged alone: a project file that moved after its judgement, before its bind, is judged again by the bind - the call
    /// binds to the project it now references; and a bind takes the judgement whole, so another bind under the same
    /// preparation judges again what the first wrote - a project the first asked again, its answer held, asked nothing.
    /// </summary>
    [Fact]
    public async Task WhatASyncJudgedOfATree_IsWhatItsBindTakes_ForTheTreeAsItWasJudged_AndOnce()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App), Project("Other", Other)]);
        await tree.BindAsync();
        var preparation = tree.Preparation();

        Assert.False(await tree.MovedAsync(preparation));

        tree.Add(Project("App", App, references: ["Lib"]));
        var bound = await tree.BindAsync(preparation);

        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], CSharpTrees.Targets(bound["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));

        preparation = tree.Preparation();
        tree.Put("Other/Other.csproj", tree.Text("Other/Other.csproj").Replace("</Project>", "  <!-- moved -->\n</Project>", StringComparison.Ordinal));
        var asked = tree.Build.Started.Count;
        await tree.BindAsync(preparation);

        Assert.Equal([temp.Combine("Other", "Other.csproj")], Asked(tree, asked));

        asked = tree.Build.Started.Count;
        await tree.BindAsync(preparation);

        Assert.Empty(Asked(tree, asked));
    }

    /// <summary>
    /// What a sync judged of a tree is of the tree at its resolver's place alone, which is that tree's
    /// (<see cref="CodeGraphTree.Place"/>): the same files bound under the same preparation with another place - where
    /// nothing of its projects is kept - are judged as they stand there, each project asked of its build tool.
    /// </summary>
    [Fact]
    public async Task WhatASyncJudgedOfATree_IsNoJudgementOfItsFilesAtAnotherPlace()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        await tree.BindAsync();
        var preparation = tree.Preparation();

        Assert.False(await tree.MovedAsync(preparation));

        var asked = tree.Build.Started.Count;
        await tree.BindAsync(preparation, "elsewhere");

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Lib", "Lib.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// A copy a build makes of what it references (copy-local, <see cref="CSharpBuild.Copies"/>) is the file of the
    /// project that writes what it copies, at any remove - a copy of a copy is of what
    /// that one copies, copies that copy one another each other's, a build copying a file onto itself the file's own - and
    /// of none where no build of the repository writes what it copies; the key a project is bound by holds each copy.
    /// </summary>
    [Fact]
    public void ACopyABuildMakesOfAProjectsAssembly_IsThatProjects_AtAnyRemove()
    {
        using var temp = new TempDirectory();
        var paths = PathCase.In(CSharpTrees.Files, temp.Path);
        var lib = Read("Lib", outputs: [temp.Combine("Lib", "bin", "Lib.dll")]);
        var shared = Read("S", outputs: [temp.Combine("shared", "S.dll")]);
        var app = Read(
            "App",
            copies:
            [
                new(temp.Combine("App", "bin", "Lib.dll"), temp.Combine("Lib", "bin", "Lib.dll")),
                new(temp.Combine("App", "bin", "N.dll"), temp.Combine("packages", "N.dll")),
                new(temp.Combine("shared", "S.dll"), temp.Combine("shared", "S.dll")),
            ]);
        var tool = Read(
            "Tool",
            copies:
            [
                new(temp.Combine("Tool", "bin", "Lib.dll"), temp.Combine("App", "bin", "Lib.dll")),
                new(temp.Combine("one", "Lib.dll"), temp.Combine("two", "Lib.dll")),
                new(temp.Combine("one", "Lib.dll"), temp.Combine("Lib", "bin", "Lib.dll")),
            ]);
        var back = Read("Back", copies: [new(temp.Combine("two", "Lib.dll"), temp.Combine("one", "Lib.dll"))]);
        var writers = Writers(lib, shared, app, tool, back);

        Assert.Equal([temp.Combine("Lib", "Lib.csproj")], writers.Writing(temp.Combine("App", "bin", "Lib.dll")));
        Assert.Equal([temp.Combine("Lib", "Lib.csproj")], writers.Writing(temp.Combine("Tool", "bin", "Lib.dll")));
        Assert.Equal([temp.Combine("Lib", "Lib.csproj")], writers.Writing(temp.Combine("one", "Lib.dll")));
        Assert.Equal([temp.Combine("Lib", "Lib.csproj")], writers.Writing(temp.Combine("two", "Lib.dll")));
        Assert.Equal([temp.Combine("S", "S.csproj")], writers.Writing(temp.Combine("shared", "S.dll")));
        Assert.Empty(writers.Writing(temp.Combine("App", "bin", "N.dll")));
        Assert.Empty(writers.Writing(temp.Combine("packages", "N.dll")));
        Assert.NotEqual(writers.Key, Writers(lib, shared, Read("App"), tool, back).Key);

        CSharpProjectSources Read(string name, IReadOnlyList<string>? outputs = null, IReadOnlyList<CSharpCopy>? copies = null)
            => new(
                new CSharpProjectRead(temp.Combine(name, name + ".csproj"), [new CSharpBuild("net10.0", ["/target:library", name + ".cs"], []) { Outputs = outputs ?? [], Copies = copies ?? [] }], null),
                [new CSharpGenerated([], null)]);

        CSharpWriters Writers(params CSharpProjectSources[] projects)
            => CSharpTrees.Writers(new CSharpCompilations(CSharpTrees.Files, paths, temp.Path, CSharpTrees.PlaceOf(temp.Path)), projects);
    }

    /// <summary>
    /// A chain of copies, each of the one before, is bound to the project that writes the first in work linear in the chain:
    /// the table of which project writes or copies each file made.
    /// </summary>
    [Fact]
    public void AChainOfCopiesOfCopies_IsBoundInWorkLinearInTheChain()
    {
        using var temp = new TempDirectory();
        var paths = PathCase.In(CSharpTrees.Files, temp.Path);

        LinearWork.Grows(
            size =>
            {
                var projects = Enumerable.Range(0, size).Select(at => new CSharpProjectSources(
                    new CSharpProjectRead(
                        temp.Combine($"P{at}", $"P{at}.csproj"),
                        [new CSharpBuild("net10.0", ["/target:library", $"P{at}.cs"], []) { Outputs = at == 0 ? [Dll(0)] : [], Copies = at == 0 ? [] : [new CSharpCopy(Dll(at), Dll(at - 1))] }],
                        null),
                    [new CSharpGenerated([], null)])).ToList();
                var compilations = new CSharpCompilations(CSharpTrees.Files, paths, temp.Path, CSharpTrees.PlaceOf(temp.Path));
                CSharpWriters? writers = null;

                var steps = DssHarness.Core.Work.Counted(() => writers = CSharpTrees.Writers(compilations, projects));

                Assert.All(Enumerable.Range(0, size), at => Assert.Equal([temp.Combine("P0", "P0.csproj")], writers!.Writing(Dll(at))));
                return steps;
            },
            20,
            "binding a chain of copies of copies");

        string Dll(int at) => temp.Combine($"P{at}", "bin", "L.dll");
    }

    /// <summary>
    /// A file a step of a project's build reads to write what its compiler is given - one it embeds, a protocol buffers file -
    /// outside the project's folder, as its build tool names it, asks the build tool again of that project as it moves, and
    /// as a file comes beside it, where a glob of its build may take it; of no other project, nor as a file comes in a
    /// folder no project reads; and binds nothing again where what it answers held.
    /// </summary>
    [Fact]
    public async Task AFileABuildReadsOutsideItsProjectsFolder_AsksItsProjectAgainAsItMovesAndAsOneComesBesideIt_AndNoOther()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain) with { Embedded = ["Shared/logo.txt"], Protos = ["Protos/shop.proto"] }, Project("Other", Other)]);
        tree.Put("Shared/logo.txt", "one\n");
        tree.Put("Protos/shop.proto", "syntax = \"proto3\";\n");
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put("Shared/logo.txt", "two\n");
        var moved = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
        Assert.All(first, file => Assert.Same(file.Value.Extract, moved[file.Key].Extract));

        asked = tree.Build.Started.Count;
        tree.Put("Protos/stock.proto", "syntax = \"proto3\";\n");
        var came = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
        Assert.All(first, file => Assert.Same(file.Value.Extract, came[file.Key].Extract));

        asked = tree.Build.Started.Count;
        tree.Put("Elsewhere/notes.txt", "three\n");
        await tree.BindAsync();

        Assert.Empty(Asked(tree, asked));
    }

    /// <summary>
    /// A file a step of a project's build reads outside its folder, named by the build tool in another case than the tree lists
    /// it, is the tree's file where the tree's file system finds a name in any case - asked of it, flipped where the system's own
    /// tells the cases apart: its folder is the listed one, so a file coming beside it, where a glob of the build may take it,
    /// asks the project again.
    /// </summary>
    [Fact]
    public async Task AFolderABuildReads_NamedInAnotherCase_IsTheListedFolder_AsTheTreesFileSystemComparesPaths()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain) with { Embedded = ["Shared/logo.txt"] }]);
        tree.Put("shared/logo.txt", "one\n");
        tree.Files.FlipsCase = !PathCase.In(tree.Files, temp.Path).Equals("a", "A");
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put("shared/banner.txt", "two\n");
        await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// A folder a project's build writes to, named by its build tool in another case than the tree lists it, is that folder
    /// where the tree's file system finds a name in any case - asked of it, flipped where the system's own tells the cases
    /// apart: a file the tree lists below it is what the build writes, never what it reads, so its moving asks nothing again.
    /// </summary>
    [Fact]
    public async Task AFolderABuildWritesTo_NamedInAnotherCase_IsThatFolder_AsTheTreesFileSystemComparesPaths()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain) with { OutDir = "Out/" }]);
        tree.Put("App/out/made.txt", "one\n");
        tree.Files.FlipsCase = !PathCase.In(tree.Files, temp.Path).Equals("a", "A");
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        tree.Put("App/out/made.txt", "two\n");
        await tree.BindAsync();

        Assert.Empty(Asked(tree, asked));
    }

    /// <summary>
    /// A file added in a folder a project's build writes to, named by its build tool in another case than the tree lists it, is
    /// told no unit of that project where the tree's file system finds a name in any case - asked of it, flipped where the
    /// system's own tells the cases apart: what the build writes there is none of the project's sources, as its bind reads it.
    /// The file is the change a comparison names beside the view its last bind linked, as a comparison tells it: the units
    /// are read off the tree's index only where it stands for that view (<c>CSharpResolver.StandsFor</c>).
    /// </summary>
    [Fact]
    public async Task AFileAddedInAFolderABuildWritesTo_NamedInAnotherCase_IsToldNoUnitOfItsProject_AsTheTreesFileSystemComparesPaths()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain) with { OutDir = "Out/" }]);
        tree.Files.FlipsCase = !PathCase.In(tree.Files, temp.Path).Equals("a", "A");
        await tree.BindAsync();
        Directory.CreateDirectory(temp.Combine("App", "out"));
        File.WriteAllText(temp.Combine("App", "out", "Made.cs"), "public static class Made { }\n");

        var told = (await tree.UnitsOfAsync("App/out/Made.cs"))("App/out/Made.cs");

        Assert.Equal([], told.Names);
        Assert.Equal("no build of a project's record compiles it, and no project holds it in its folder", told.Untold);
    }

    /// <summary>
    /// What a project's builds write in the tree - its assembly, its symbols, its reference assembly, a resource a step of it
    /// writes that it embeds - below the folders its build tool says they write to, beside it or under an artifacts folder
    /// outside it, where a file its analyzers are given stands too, asks the build tool nothing again and binds nothing
    /// again, though the tree lists it (one that does not ignore bin and obj) and it is written again: what its builds write
    /// is never what they read.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WhatABuildWritesInTheTree_AsksNothingAgain_WhereverItsBuildToolSaysItWrites(bool artifacts)
    {
        using var temp = new TempDirectory();
        var (output, intermediate) = artifacts ? ("artifacts/bin/App/debug", "artifacts/obj/App/debug") : ("App/bin/Debug/net10.0", "App/obj/Debug/net10.0");
        using var tree = new Tree(temp, [Project("App", Plain, additional: [$"{intermediate}/words.txt"]) with { Embedded = [$"{intermediate}/App.Strings.resources"], Artifacts = artifacts ? "artifacts" : null }, Project("Other", Other)]);
        tree.Put($"{intermediate}/words.txt", "one\n");
        tree.Put($"{intermediate}/App.Strings.resources", "written\n");
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        foreach (var text in new[] { "built\n", "built again\n" })
        {
            tree.Put($"{output}/App.dll", text);
            tree.Put($"{output}/App.pdb", text);
            tree.Put($"{intermediate}/App.pdb", text);
            tree.Put($"{intermediate}/refint/App.dll", text);
            tree.Put($"{intermediate}/App.Strings.resources", text);
            var built = await tree.BindAsync();

            Assert.Empty(Asked(tree, asked));
            Assert.All(first, file => Assert.Same(file.Value.Extract, built[file.Key].Extract));
        }
    }

    /// <summary>
    /// A file a step of a project's build reads that the tree does not list - one outside it, embedded by its full path, or
    /// one of its project's folder the tree keeps out - rewritten, no file of the tree moved, is what the resolver read
    /// moving, told by its content, though its builds write their assembly to its project's folder itself: a folder that
    /// holds the project holds what it reads too, never set apart as what its builds write. That project alone is asked of
    /// its build tool again, binding nothing again where what it answers held; and then nothing moved.
    /// </summary>
    [Theory]
    [InlineData("outside")]
    [InlineData("kept out")]
    [InlineData("kept out, written in place")]
    public async Task AFileABuildReadsTheTreeDoesNotList_RewrittenMovesWhatTheResolverRead_ByItsContent(string where)
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var logo = where == "outside" ? outside.Combine("logo.txt") : temp.Combine("App", "Kept", "logo.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(logo)!);
        File.WriteAllText(logo, "one\n");
        using var tree = new Tree(temp, [Project("App", Plain) with { Embedded = [logo], OutDir = where.EndsWith("in place", StringComparison.Ordinal) ? "." : null }, Project("Other", Other)]);
        var first = await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        Assert.False(await tree.MovedAsync());

        File.WriteAllText(logo, "two\n");

        Assert.True(await tree.MovedAsync());

        var again = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
        Assert.All(first, file => Assert.Same(file.Value.Extract, again[file.Key].Extract));
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A sync by paths of one source judges and binds what its change reaches alone, by the tree's index
    /// (<see cref="CSharpTreeIndex"/>): in trees of 3, 6 and 9 projects alike, each compiling a file of its own and reading
    /// an assembly outside the tree of its own besides the inputs outside the tree they all read, its judgement takes a step
    /// for each distinct input outside the tree the index stamps with what reading its stamp takes - the host's look for a
    /// global.json from a project's folder walks that folder to the nearest one a look of this sync knew - so each three
    /// projects more add as many steps to it, its bind as many steps whatever the tree holds, and the source's file alone is
    /// answered - after a judgement of a change that moved nothing of the tree, which leaves what the process holds of it
    /// held, so the next takes the tree on from that, never from the index on disk. Red where the judgement goes through the
    /// projects for each stamp or each project, or the bind through the projects at all.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsOfOneSource_TakesAsManyStepsMoreForEachProjectMore_AndBindsInAsManyWhateverTheTreeHolds()
    {
        var measured = new List<long>();
        var judged = new List<long>();
        var stamped = new List<int>();
        var api = MsbuildDouble.Emit("Api", Held);

        foreach (var size in new[] { 3, 6, 9 })
        {
            using var temp = new TempDirectory();
            using var outside = new TempDirectory();
            var names = Enumerable.Range(0, size).Select(at => $"p{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}").ToList();

            foreach (var name in names)
            {
                File.WriteAllBytes(outside.Combine($"{name}.Api.dll"), api);
            }

            using var tree = new Tree(temp, [.. names.Select(name => Project(name, Chained(name), assemblies: [outside.Combine($"{name}.Api.dll")]))]);
            var source = $"{names[0]}/{names[0]}.cs";
            var changed = new HashSet<string>([source], StringComparer.Ordinal);
            await tree.BindAsync();

            tree.Edit(source, Chained(names[0]) + "// one\n");
            await tree.BindAsync(changed);

            Assert.False(await tree.MovedAsync(changed));

            tree.Edit(source, Chained(names[0]) + "// two\n");
            var preparation = tree.Preparation();
            judged.Add(await Work.CountedAsync(() => tree.MovedAsync(changed, preparation)));
            stamped.Add(tree.Stamped());
            IReadOnlyDictionary<string, CodeGraphBoundFile>? bound = null;
            measured.Add(await Work.CountedAsync(async () => bound = await tree.BindAsync(preparation, changed: changed)));

            Assert.Equal([source], bound!.Keys);
        }

        Assert.True(stamped[1] - stamped[0] >= 3);
        Assert.Equal(stamped[1] - stamped[0], stamped[2] - stamped[1]);

        // Linear in what the index stamps: each three projects more add as many steps, a stamp's reading included.
        Assert.True(judged[1] - judged[0] >= stamped[1] - stamped[0]);
        Assert.Equal(judged[1] - judged[0], judged[2] - judged[1]);
        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>
    /// The projects of a tree whose builds run another SDK than the tree's are bound by that SDK's compiler in work linear in
    /// them: each twice as many takes as many steps more. Red where its share looks at every build for each of its projects, a
    /// step each looked at.
    /// </summary>
    [Fact]
    public async Task ProjectsOfAnotherSdk_AreBoundInWorkLinearInThem()
    {
        var measured = new Dictionary<int, long>();

        foreach (var size in new[] { 3, 6, 9 })
        {
            using var temp = new TempDirectory();
            var names = Named(size);
            using var tree = new Tree(temp, [.. names.Select(name => Project(name, Chained(name)))], compilers: true);

            foreach (var name in names)
            {
                tree.Build.RunsSdk(temp.Combine(name, name + ".csproj"), "18.8.8");
            }

            IReadOnlyDictionary<string, CodeGraphBoundFile>? bound = null;
            measured[size] = await Work.CountedAsync(async () => bound = await tree.BindAsync());

            Assert.Equal(size, bound!.Count);
            Assert.All(bound.Values, file => Assert.Empty(file.Extract.Dynamic));
        }

        LinearWork.Grows(size => measured[size], 3, "binding the projects of another SDK");
    }

    /// <summary>
    /// A sync by paths of one source of a project whose build runs another SDK than the tree's binds in as many steps in trees
    /// of 3, 6 and 9 projects alike: that SDK's compiler reads the tree's tables where they stand. Red where each bind makes
    /// it a table of its own of every project.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsOfAProjectOfAnotherSdk_BindsInAsManyStepsWhateverTheTreeHolds()
    {
        var measured = new List<long>();

        foreach (var size in new[] { 3, 6, 9 })
        {
            using var temp = new TempDirectory();
            var names = Named(size);
            using var tree = new Tree(temp, [.. names.Select(name => Project(name, Chained(name)))], compilers: true);
            tree.Build.RunsSdk(temp.Combine(names[0], names[0] + ".csproj"), "18.8.8");
            var source = $"{names[0]}/{names[0]}.cs";
            var changed = new HashSet<string>([source], StringComparer.Ordinal);
            await tree.BindAsync();

            tree.Edit(source, Chained(names[0]) + "// one\n");
            var preparation = tree.Preparation();
            Assert.False(await tree.MovedAsync(changed, preparation));
            IReadOnlyDictionary<string, CodeGraphBoundFile>? bound = null;
            measured.Add(await Work.CountedAsync(async () => bound = await tree.BindAsync(preparation, changed: changed)));

            Assert.Equal([source], bound!.Keys);
        }

        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>
    /// Two more SDKs the projects' builds run cost as many steps in trees of 4, 8 and 12 projects alike, every second one
    /// referencing the one before it, of another SDK: each SDK's compiler is told of its own projects alone, asks the one plan
    /// of any other it references and reads the tree's tables where they stand, so the work is linear in the projects however many SDKs they run. Red where each SDK's compiler plans, reads or goes through
    /// every project of the tree.
    /// </summary>
    [Fact]
    public async Task EachSdkMoreTheProjectsRun_CostsTheSame_WhateverTheTreeHolds()
    {
        var more = new List<long>();

        foreach (var size in new[] { 4, 8, 12 })
        {
            more.Add(await BoundAsync(size, sdks: 4) - await BoundAsync(size, sdks: 2));
        }

        Assert.Equal(more[0], more[1]);
        Assert.Equal(more[0], more[2]);

        // The steps a first bind takes of that many projects, each run by one of that many SDKs in turn, none the tree's.
        static async Task<long> BoundAsync(int size, int sdks)
        {
            using var temp = new TempDirectory();
            var names = Named(size);
            using var tree = new Tree(temp, [.. names.Select((name, at) => at % 2 == 0 ? Project(name, Chained(name)) : Project(name, Stepping(name, $"{names[at - 1]}.Step.Go()"), references: [names[at - 1]]))], compilers: true);

            for (var at = 0; at < size; at++)
            {
                tree.Build.RunsSdk(temp.Combine(names[at], names[at] + ".csproj"), $"18.8.{at % sdks}");
            }

            IReadOnlyDictionary<string, CodeGraphBoundFile>? bound = null;
            var steps = await Work.CountedAsync(async () => bound = await tree.BindAsync());

            Assert.Equal(size, bound!.Count);
            Assert.True(steps > size);

            for (var at = 0; at < size; at += 2)
            {
                var (first, second) = (names[at], names[at + 1]);
                Assert.Empty(bound[$"{first}/{first}.cs"].Extract.Dynamic);
                Assert.Equal(CodeGraphResolverMarks.PartlyBound, Assert.Single(bound[$"{second}/{second}.cs"].Extract.Dynamic).Kind);
                Assert.Equal([$"csharp:/{first}/{first}.Step.Go()"], Targets(bound[$"{second}/{second}.cs"].Extract, $"csharp:/{second}/{second}.Step.Go()", "Go"));
            }

            return steps;
        }
    }

    /// <summary>
    /// A sync by paths of one source whose body changed reads the extracts of the files its code names something of, and of no
    /// other its project compiles: of 4 and of 16 files beside it alike, the one it calls into, once - and the file is bound to
    /// what that one declares. Red where the bind reads the extract of each file it keeps, or of each its project compiles.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsOfABody_ReadsTheExtractsOfTheFilesItNamesAlone()
    {
        foreach (var size in new[] { 4, 16 })
        {
            using var temp = new TempDirectory();
            var beside = Enumerable.Range(0, size).Select(at => $"Shared/{Beside(at)}.cs").ToList();
            using var tree = new Tree(temp, [Project("App", Body(1), shared: beside)]);

            for (var at = 0; at < size; at++)
            {
                tree.Edit(beside[at], $"namespace Shared;\npublic static class {Beside(at)} {{ public static int Go() => {at}; }}\n");
            }

            await tree.BindAsync();
            tree.Edit("App/App.cs", Body(2));
            tree.Extracts.Clear();
            var bound = await tree.BindAsync(new HashSet<string>(["App/App.cs"], StringComparer.Ordinal));

            Assert.Empty(tree.Wholes);
            Assert.Equal(["App/App.cs"], bound.Keys);
            Assert.Equal(["csharp:/App/Shared.S002.Go()"], Targets(bound["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Go"));
            Assert.Equal(["Shared/S002.cs"], tree.Extracts.Where(path => path.EndsWith(".cs", StringComparison.Ordinal)));
        }

        static string Beside(int at) => $"S{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}";
        static string Body(int more) => $"namespace App;\npublic static class Use {{ public static int Go() => Shared.S002.Go() + {more}; }}\n";
    }

    /// <summary>
    /// A sync by paths of one source of a project of each of 2 and 4 other SDKs, each referencing one project nothing changed,
    /// costs the two SDKs more the same whatever that project declares, 8, 16 and 24 members alike: what it declares is put in
    /// the one table of the bind once, read there by each SDK's compiler. Red where each SDK's compiler goes through what the
    /// files not bound again declare.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsOfProjectsOfEachSdk_CostsEachSdkMoreTheSame_WhateverTheProjectTheyReferenceDeclares()
    {
        var more = new List<long>();

        foreach (var size in new[] { 8, 16, 24 })
        {
            more.Add(await BoundAsync(size, sdks: 4) - await BoundAsync(size, sdks: 2));
        }

        Assert.True(more[0] > 0);
        Assert.Equal(more[0], more[1]);
        Assert.Equal(more[0], more[2]);

        // The steps a bind by the change of one source of a project of each of that many SDKs takes, the project each references declaring that many members.
        static async Task<long> BoundAsync(int size, int sdks)
        {
            using var temp = new TempDirectory();
            var names = Named(sdks);
            var members = string.Concat(Named(size).Select(name => $"    public static int {name}() => 1;\n"));
            using var tree = new Tree(temp, [Project("Base", $"namespace Base;\npublic static class Step\n{{\n{members}}}\n"), .. names.Select(name => Project(name, Stepping(name, "Base.Step.p000()"), references: ["Base"]))], compilers: true);

            for (var at = 0; at < sdks; at++)
            {
                tree.Build.RunsSdk(temp.Combine(names[at], names[at] + ".csproj"), $"18.8.{at}");
            }

            await tree.BindAsync();
            string[] sources = [.. names.Select(name => $"{name}/{name}.cs")];
            names.ForEach(name => tree.Edit($"{name}/{name}.cs", Stepping(name, "Base.Step.p000()") + "// one\n"));
            var changed = new HashSet<string>(sources, StringComparer.Ordinal);
            var preparation = tree.Preparation();
            Assert.False(await tree.MovedAsync(changed, preparation));
            IReadOnlyDictionary<string, CodeGraphBoundFile>? bound = null;
            var steps = await Work.CountedAsync(async () => bound = await tree.BindAsync(preparation, changed: changed));

            Assert.Empty(tree.Wholes);
            Assert.Equal(sources, bound!.Keys.Order(StringComparer.Ordinal));
            Assert.All(names, name => Assert.Equal(["csharp:/Base/Base.Step.p000()"], Targets(bound[$"{name}/{name}.cs"].Extract, $"csharp:/{name}/{name}.Step.Go()", "p000")));
            return steps;
        }
    }

    /// <summary>
    /// A tree's projects are keyed in work linear in them, a step each character digested: a first bind of 3, 6 and 9
    /// projects takes as many steps more for each three more, what the keys hold of the repository's assemblies - a line for
    /// each project at the least - digested once for them all; and a sync by paths of one source digests none of that again:
    /// it binds in as many steps whatever the tree holds, and in a thousand more where the command line its project's key
    /// holds is a thousand characters longer. Red where a key holds the text of the assemblies, where they are digested anew
    /// for each project or each bind, and where a key's characters are no step.
    /// </summary>
    [Fact]
    public async Task KeyingATreesProjects_IsLinearInThem_AndASyncByPathsDigestsNothingOfTheTreesAssembliesAgain()
    {
        var whole = new Dictionary<int, long>();
        var again = new List<long>();

        foreach (var size in new[] { 3, 6, 9 })
        {
            var (first, next) = await KeyedAsync(size, "ONE");
            whole[size] = first;
            again.Add(next);
        }

        LinearWork.Grows(size => whole[size], 3, "keying a tree's projects");
        Assert.Equal(again[0], again[1]);
        Assert.Equal(again[0], again[2]);

        // The premise: each character a key holds is a step.
        Assert.Equal(again[0] + 1000, (await KeyedAsync(3, "ONE" + new string('E', 1000))).Again);

        // The steps the first bind of a tree of that many projects takes, the first's build defining that symbol, and those a
        // sync by paths of that one's source takes after it.
        static async Task<(long First, long Again)> KeyedAsync(int size, string defined)
        {
            using var temp = new TempDirectory();
            var names = Named(size);
            using var tree = new Tree(temp, [.. names.Select(name => Project(name, Chained(name)))]);
            tree.Build.Amends(temp.Combine(names[0], names[0] + ".csproj"), arguments => [.. arguments, $"/define:{defined}"]);
            IReadOnlyDictionary<string, CodeGraphBoundFile>? bound = null;
            var first = await Work.CountedAsync(async () => bound = await tree.BindAsync());
            Assert.Equal(size, bound!.Count);

            var source = $"{names[0]}/{names[0]}.cs";
            var changed = new HashSet<string>([source], StringComparer.Ordinal);
            tree.Edit(source, Chained(names[0]) + "// one\n");
            var preparation = tree.Preparation();
            Assert.False(await tree.MovedAsync(changed, preparation));
            var next = await Work.CountedAsync(async () => bound = await tree.BindAsync(preparation, changed: changed));
            Assert.Equal([source], bound.Keys);
            return (first, next);
        }
    }

    /// <summary>The names of <paramref name="size"/> projects, in order, each as long as any.</summary>
    private static List<string> Named(int size) => [.. Enumerable.Range(0, size).Select(at => $"p{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}")];

    /// <summary>
    /// A sync by paths of one source in a process begun again - its judgement taking the tree on from the index on disk
    /// (<see cref="CSharpIndexedBind"/>), with the writing of the index it read - binds in
    /// as many steps in trees of 3, 6 and 9 projects alike, each compiling a file of its own and reading an assembly
    /// outside the tree of its own: its bind, once it holds the place, finds the index it went by still the last on disk and
    /// never judges the tree again, and the source's file alone is answered. Red where a judgement taken from the index on disk
    /// keeps no writing it read, so each first bind by a change of a process begun again judges the tree again under its hold.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsOfOneSourceInAProcessBegunAgain_BindsInAsManyStepsWhateverTheTreeHolds()
    {
        var measured = new List<long>();
        var api = MsbuildDouble.Emit("Api", Held);

        foreach (var size in new[] { 3, 6, 9 })
        {
            using var temp = new TempDirectory();
            using var outside = new TempDirectory();
            var names = Enumerable.Range(0, size).Select(at => $"p{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}").ToList();

            foreach (var name in names)
            {
                File.WriteAllBytes(outside.Combine($"{name}.Api.dll"), api);
            }

            using var tree = new Tree(temp, [.. names.Select(name => Project(name, Chained(name), assemblies: [outside.Combine($"{name}.Api.dll")]))]);
            var source = $"{names[0]}/{names[0]}.cs";
            var changed = new HashSet<string>([source], StringComparer.Ordinal);
            await tree.BindAsync();
            tree.Restart();

            tree.Edit(source, Chained(names[0]) + "// one\n");
            var preparation = tree.Preparation();

            // The premise: the change, a source's text, moves nothing a project read, so the judgement asks no project again
            // (CodeGraphJudgement.Moved), as in the process that bound the tree.
            Assert.False(await tree.MovedAsync(changed, preparation));

            IReadOnlyDictionary<string, CodeGraphBoundFile>? bound = null;
            measured.Add(await Work.CountedAsync(async () => bound = await tree.BindAsync(preparation, changed: changed)));

            Assert.Equal([source], bound!.Keys);
        }

        Assert.True(measured[0] > 0);
        Assert.Equal(measured[0], measured[1]);
        Assert.Equal(measured[0], measured[2]);
    }

    /// <summary>
    /// A sync by paths stopped between its judgement and its bind - its change judged, never bound, its base left as it was
    /// - leaves nothing the process held taken on by that change: with the file it added taken out again, a sync by paths of
    /// another project's file and then one of a file of the project the stopped change reached bind every file as a whole
    /// sync of that tree binds it, the listing never holding the file that is not there.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsStoppedBetweenItsJudgementAndItsBind_LeavesNothingItTookOnHeld_AndLaterSyncsBindAsAWholeSync()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        tree.Edit("App/Added.cs", "namespace App;\npublic static class Added { public static int Go() => 1; }\n");

        Assert.True(await tree.MovedAsync(new HashSet<string>(["App/Added.cs"], StringComparer.Ordinal)));

        tree.Remove("App/Added.cs");
        tree.Edit("Other/Other.cs", Other + "// moved\n");
        await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));
        tree.Edit("App/App.cs", App + "// moved\n");
        var bound = await tree.BindAsync(new HashSet<string>(["App/App.cs"], StringComparer.Ordinal));
        var whole = await tree.BindAsync();

        Assert.Contains("App/App.cs", bound.Keys);
        Assert.All(bound, file => Assert.Same(file.Value.Extract, whole[file.Key].Extract));
    }

    /// <summary>
    /// A sync by paths in a process begun again binds by the tree's index (<see cref="CSharpIndexedBind"/>), reading the record
    /// of each project its change reaches alone: with every record taken out, the project the change reaches is asked again,
    /// as a whole sync asks it, and no other is read - its file bound as a whole sync binds it; the next whole sync asks the
    /// others, as their records do not read.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsInAProcessBegunAgain_ReadsTheRecordsOfWhatItsChangeReachesAlone_BindingAsAWholeSyncBinds()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        tree.Restart();
        tree.ForgetRecords();
        tree.Edit("Other/Other.cs", Other + "// moved\n");
        var asked = tree.Build.Started.Count;

        var bound = await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));

        Assert.Equal([temp.Combine("Other", "Other.csproj")], Asked(tree, asked));
        Assert.Equal(["Other/Other.cs"], bound.Keys);

        asked = tree.Build.Started.Count;
        var whole = await tree.BindAsync();

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Lib", "Lib.csproj")], Asked(tree, asked));
        Assert.Same(bound["Other/Other.cs"].Extract, whole["Other/Other.cs"].Extract);
    }

    /// <summary>
    /// A bind by a change in a process begun again that comes to plan a project whose record does not read - one its judgement
    /// never reached, which the project the change reaches references, or whose key holds that project's - binds every project, each whose record does not read
    /// prepared and asked again as a whole sync asks it - one its judgement did not name prepared as the bind comes to it
    /// (<see cref="CodeGraphResolveRequest.PrepareAsync"/>): every file bound as a whole sync binds it, none bound to
    /// nothing - the change's file and each bound again answered, every other kept as the graph holds it, its tag what a whole
    /// sync gives it - and why it bound the tree whole said once (<see cref="CSharpResolver.WholeUnread"/>). Its premise checked within:
    /// a whole sync of the same tree in a process begun again with no record readies every project. Red where such a project
    /// is asked unprepared, or the tree is bound whole in silence.
    /// </summary>
    /// <param name="path">The file the change names.</param>
    /// <param name="text">What it held.</param>
    [Theory]
    [InlineData("App/App.cs", App)]
    [InlineData("Lib/Lib.cs", Lib)]
    public async Task ABindByAChangeThatPlansAProjectWhoseRecordDoesNotRead_BindsEveryProject_EachAskedAsAWholeSyncAsksIt(string path, string text)
    {
        string[] projects = ["App/App.csproj", "Lib/Lib.csproj", "Other/Other.csproj"];
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        var first = await tree.BindAsync();
        tree.Restart();
        tree.ForgetRecords();
        tree.Edit(path, text + "// moved\n");
        var asked = tree.Build.Started.Count;

        var bound = await tree.BindAsync(new HashSet<string>([path], StringComparer.Ordinal));

        // The premise: a whole sync of the tree in a process begun again with no record readies every project.
        Assert.Equal(projects, await WholeReadiesAsync());

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Lib", "Lib.csproj"), temp.Combine("Other", "Other.csproj")], Asked(tree, asked));
        Assert.Equal([("bound", CSharpResolver.WholeUnread)], tree.Wholes);
        Assert.Equal(projects, Readied(tree, temp, asked));
        // A bind told its change answers the change's file and each it bound again; every other keeps what the graph holds.
        Assert.Equal([path], bound.Keys);
        Assert.DoesNotContain(bound.Values, file => file.Tag.StartsWith(CodeGraphResolvers.Failed, StringComparison.Ordinal));
        Assert.Same(first["Other/Other.cs"].Extract, tree.HeldOf("Other/Other.cs"));

        // Lib's file reads nothing of App, so a change of App leaves it as it was bound.
        Assert.Equal(path == "App/App.cs", ReferenceEquals(first["Lib/Lib.cs"].Extract, tree.HeldOf("Lib/Lib.cs")));

        // Each project the tree's build tool was asked to ready since its asked-th start, by its path from the root, in order.
        static IReadOnlyList<string> Readied(Tree tree, TempDirectory temp, int asked)
            => [.. tree.Build.Started.Skip(asked).Where(Readies).Select(request => Path.GetRelativePath(temp.Path, MsbuildDouble.Given(request)[1]).Replace('\\', '/')).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        // What a whole sync of the same tree, bound once, readies in a process begun again with no record.
        static async Task<IReadOnlyList<string>> WholeReadiesAsync()
        {
            using var temp = new TempDirectory();
            using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
            await tree.BindAsync();
            tree.Restart();
            tree.ForgetRecords();
            var asked = tree.Build.Started.Count;
            await tree.BindAsync();
            return Readied(tree, temp, asked);
        }
    }

    /// <summary>
    /// A bind by a change binds every project, saying why once, where a project the change asks again comes back otherwise than
    /// the bind by the change can take the rest on with: its build came to write another file, which another project's build
    /// may be given by its path (<see cref="CSharpResolver.WholeWriters"/>); came to name its assembly otherwise, which its
    /// declarations are named under (<see cref="CSharpResolver.WholeRenamed"/>); or came to compile a file a project the change
    /// does not reach compiles, which is bound again with it (<see cref="CSharpResolver.WholeUnplanned"/>) - each command line
    /// moved by the build tool alone (<see cref="MsbuildDouble.Amends"/>), as nothing the change names moves it. Each file is
    /// answered whose project's key moved, as a whole sync answers it - and a file another project compiles too now, whose declarations are of both, never the
    /// one beside it there, which names none of them. Red where such a bind takes the rest on as the last bind left it, or falls back in
    /// silence.
    /// </summary>
    [Theory]
    [InlineData("writes")]
    [InlineData("renamed")]
    [InlineData("unplanned")]
    public async Task AProjectAskedAgainThatComesBackOtherwise_BindsEveryProject_SayingWhy(string how)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("Other", Other)]);
        var lib = temp.Combine("Lib", "Lib.csproj");
        tree.Put("Lib/notes.txt", "one\n");
        await tree.BindAsync();
        tree.Put("Lib/notes.txt", "two\n");
        await tree.BindAsync(new HashSet<string>(["Lib/notes.txt"], StringComparer.Ordinal));
        (Func<IReadOnlyList<string>, IEnumerable<string>> Amend, string Why) moved = how switch
        {
            "writes" => (arguments => arguments.Select(argument => argument.StartsWith("/out:", StringComparison.Ordinal) ? argument.Replace("Lib.dll", "Lib.Moved.dll", StringComparison.Ordinal) : argument), CSharpResolver.WholeWriters),
            "renamed" => (arguments => arguments.Where(argument => !argument.StartsWith("/refout:", StringComparison.Ordinal)).Append("/target:module").Append("/moduleassemblyname:Renamed"), CSharpResolver.WholeRenamed),
            _ => (arguments => arguments.Append(temp.Combine("Other", "Other.cs")), CSharpResolver.WholeUnplanned),
        };
        tree.Build.Amends(lib, moved.Amend);
        tree.Put("Lib/notes.txt", "three\n");
        tree.Wholes.Clear();

        var bound = await tree.BindAsync(new HashSet<string>(["Lib/notes.txt"], StringComparer.Ordinal));

        Assert.Equal([("bound", moved.Why)], tree.Wholes);

        // A name no other project builds moves the key of its own project alone, and of those that reference it; a file of the repository's more moves no key.
        Assert.Equal(how switch { "renamed" => ["Lib/Lib.cs"], "writes" => ["Lib/Lib.cs", "Other/Other.cs"], _ => ["Other/Other.cs"] }, bound.Keys.Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A project of another SDK whose compiler no longer compiles it for a cause no file shows - the process begun again finds
    /// an assembly of it gone where the project's key read it, nothing that key reads moved - is not compiled, so a sync by paths in a process begun again that binds a file it shares, or a project that
    /// references it, binds every project, saying why (<see cref="CSharpResolver.WholeCompiler"/>): the project's own file is
    /// bound to nothing with the compiler's why, and the file it shares by the other project alone; and once the compiler
    /// compiles it again, the next such sync binds each by both. Red where the bind takes the project on as the last one left
    /// it: the bind fails, asking a compiler that compiles nothing for its share, or leaves the file bound to nothing.
    /// </summary>
    [Fact]
    public async Task AnotherSdksCompilerThatLoadsNoLonger_OrAgain_HasASyncByPathsBindEveryProject_SayingWhy()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", App, shared: ["Shared/Beside.cs"], references: ["Lib"]), Project("Lib", Lib, shared: ["Shared/Beside.cs"])], compilers: true);
        tree.Edit("Shared/Beside.cs", "internal static class Beside { internal static int Two() => 2; }\n");
        tree.Build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        string[] files = ["App/App.cs", "Lib/Lib.cs", "Shared/Beside.cs"];
        await tree.BindAsync();

        tree.CompilersGone = true;
        tree.Restart();
        tree.Edit("App/App.cs", App + "// one\n");
        var without = await tree.BindAsync(new HashSet<string>(["App/App.cs"], StringComparer.Ordinal));

        Assert.Equal([("bound", CSharpResolver.WholeCompiler)], tree.Wholes);
        Assert.Equal(files, without.Keys.Order(StringComparer.Ordinal));
        var why = Assert.Single(without["Lib/Lib.cs"].Extract.Dynamic).Why;
        Assert.StartsWith("its project 'Lib/Lib.csproj' is not compiled: SDK '18.8.8' holds no compiler at ", why, StringComparison.Ordinal);
        Assert.EndsWith($"'{CSharpCompilers.CompilerAssemblies[0]}.dll' is not there", why, StringComparison.Ordinal);
        Assert.Equal(["csharp:/App/Beside"], Declaring(without));

        tree.CompilersGone = false;
        tree.Restart();
        tree.Wholes.Clear();
        tree.Edit("App/App.cs", App + "// two\n");
        var again = await tree.BindAsync(new HashSet<string>(["App/App.cs"], StringComparer.Ordinal));

        Assert.Equal([("bound", CSharpResolver.WholeCompiler)], tree.Wholes);
        Assert.Equal(files, again.Keys.Order(StringComparer.Ordinal));
        Assert.Empty(again["Lib/Lib.cs"].Extract.Dynamic);
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], Targets(again["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Equal(["csharp:/App/Beside", "csharp:/Lib/Beside"], Declaring(again));

        // The type the shared file declares, in the unit of each project that compiles it.
        static IEnumerable<string> Declaring(IReadOnlyDictionary<string, CodeGraphBoundFile> bound)
            => bound["Shared/Beside.cs"].Extract.Nodes.Select(node => node.Id.Whole()).Where(id => id.EndsWith("/Beside", StringComparison.Ordinal)).Order(StringComparer.Ordinal);
    }

    /// <summary>
    /// The assemblies a load of the compiler another SDK holds reads are watched by the key of each project whose build runs it:
    /// one taken away, then put back, with no change reaching the project, has the next sync by paths bind the project again
    /// by its key - to nothing with the compiler's why, the project saying its build's why on itself, then by that compiler -
    /// never kept as the bind before left it, and no project but it bound again; put back while the process that met it gone
    /// still runs, that process loads it again. Red where the key holds the compiler's own file alone, where a compiler a run
    /// met with an assembly gone is kept so, and where the project no compiler compiles is answered by none.
    /// </summary>
    /// <param name="restarted">Whether the sync after it is put back is of a process begun again.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnSdksCompilerThatLoadsNoLonger_OrAgain_IsSeenByTheKeyOfEachProjectItCompiles_WithNoChangeReachingIt(bool restarted)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Lib", Lib)], compilers: true);
        var compiler = tree.Build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        var assembly = Path.Combine(compiler, "Microsoft.CodeAnalysis.dll");
        await tree.BindAsync();

        File.Move(assembly, assembly + ".aside");
        tree.Restart();
        var without = await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal));

        Assert.Empty(tree.Wholes);
        Assert.Equal(["Lib/Lib.cs"], without.Keys.Where(path => path.EndsWith(".cs", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal([$"its project 'Lib/Lib.csproj' is not compiled: SDK '18.8.8' holds no compiler at '{compiler}': 'Microsoft.CodeAnalysis.dll' is not there"], without["Lib/Lib.cs"].Extract.Dynamic.Select(mark => mark.Why));
        Assert.Equal([$"its build for net10.0 is not compiled: SDK '18.8.8' holds no compiler at '{compiler}': 'Microsoft.CodeAnalysis.dll' is not there"], tree.BuiltOf("Lib/Lib.csproj")!.Dynamic!.Select(mark => mark.Why));

        File.Move(assembly + ".aside", assembly);

        if (restarted)
        {
            tree.Restart();
        }

        var again = await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal));

        Assert.Empty(tree.Wholes);
        Assert.Equal(["Lib/Lib.cs"], again.Keys.Where(path => path.EndsWith(".cs", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Empty(again["Lib/Lib.cs"].Extract.Dynamic);
    }

    /// <summary>
    /// A version of files of two projects, one of whose compilers does not load, is bound as a bind of the tree binds them: the
    /// other's file by its compiler, and that one's to nothing with the compiler's why. Red where a share is asked of a project
    /// none of whose builds compiles: the version fails, every file of it bound to nothing.
    /// </summary>
    [Fact]
    public async Task AVersionBesideAProjectWhoseCompilerDoesNotLoad_BindsTheOthersFiles_AndThatOnesToNothingWithWhy()
    {
        const string Calls = "namespace App;\npublic static class Use { public static int Go() => One(); public static int One() => 1; }\n";
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Calls), Project("Lib", Lib)], compilers: true);
        var compiler = tree.Build.RunsSdk(temp.Combine("Lib", "Lib.csproj"), "18.8.8");
        File.Delete(Path.Combine(compiler, "Microsoft.CodeAnalysis.dll"));
        var why = $"its project 'Lib/Lib.csproj' is not compiled: SDK '18.8.8' holds no compiler at '{compiler}': 'Microsoft.CodeAnalysis.dll' is not there";
        var bound = await tree.BindAsync();

        var version = await tree.VersionAsync(("App/App.cs", Calls.Replace("=> 1", "=> 2", StringComparison.Ordinal)), ("Lib/Lib.cs", Lib + "// moved\n"));

        foreach (var (app, lib) in new[] { (bound["App/App.cs"].Extract, bound["Lib/Lib.cs"].Extract), (version["App/App.cs"], version["Lib/Lib.cs"]) })
        {
            Assert.Equal(["csharp:/App/App.Use.One()"], Targets(app, "csharp:/App/App.Use.Go()", "One"));
            Assert.Empty(app.Dynamic);
            Assert.Equal([why], lib.Dynamic.Select(mark => mark.Why));
        }
    }

    /// <summary>
    /// A project whose every source the graph keeps out, its own code let go as a judgement failed, is bound again by the next
    /// sync by paths, whatever its change names, as each file that judgement bound to nothing is: by the change alone, no
    /// project read again. Kept references no project of the tree, so nothing but its own project file being of the change
    /// reaches it. Red where only the files the graph links are of the change a failure leaves, where a project a failure let
    /// go is failing for no resolver, where the change's project file read with the blob it had lists the tree whole, or where
    /// a bind by the change takes no project the change names itself.
    /// </summary>
    [Fact]
    public async Task AProjectOfKeptOutFilesAlone_LetGoAsAJudgementFailed_IsBoundAgainByTheNextSyncByPaths()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Kept", Other)]);
        tree.Remove("Kept/Kept.cs");
        tree.Generated("Kept/Made.g.cs", "// <auto-generated/>\npublic static class Made { public static int Run() => Turn(); private static int Turn() => 1; }\n");
        await tree.BindAsync();
        Assert.Equal(["Kept/Made.g.cs"], tree.BuiltOf("Kept/Kept.csproj")!.Files);
        var asked = tree.Build.Started.Count;

        tree.Unbound("it stopped");
        Assert.Null(tree.BuiltOf("Kept/Kept.csproj"));
        await tree.BindAsync(new HashSet<string>(StringComparer.Ordinal));

        Assert.NotNull(tree.BuiltOf("Kept/Kept.csproj"));
        Assert.Equal(["Kept/Made.g.cs"], tree.BuiltOf("Kept/Kept.csproj")!.Files);

        // The index names the bindings the failure let go of: it stands for the tree no more, which is judged whole, and said.
        Assert.Equal([("judged", CSharpResolver.WholeOtherTree)], tree.Wholes);
        Assert.Equal(asked, tree.Build.Started.Count);
    }

    /// <summary>
    /// The tree's index names the tree it stands for (<see cref="CSharpTreeIndex.Tree"/>), and a sync by paths binds by it - or
    /// by what the process holds of the tree - only where that is the tree its change is of
    /// (<see cref="CodeGraphTree.SinceDigest"/>): after a sync whose bind failed once it kept the records it asked, or whose
    /// judgement failed, its files bound to nothing - the link following that sync, what the process holds the one before it,
    /// and the index the one before it or standing for none - the next sync by paths binds every file as a whole sync binds
    /// it, never by the index of a tree its change is not of, saying why it judged the tree whole
    /// (<see cref="CSharpResolver.WholeOtherTree"/>).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASyncByPathsAfterOneWhoseBindFailed_BindsAsAWholeSync_NeverByTheIndexOfAnotherTree(bool judging)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        tree.Files.Unlistable.Add(temp.Combine("resolved", "projects"));
        tree.Edit("App/App.cs", App + "// moved\n");

        var failed = judging ? tree.Unbound("its toolchain failed") : await tree.BindAsync();

        Assert.Equal(["App/App.cs", "Lib/Lib.cs", "Other/Other.cs"], failed.Keys.Order(StringComparer.Ordinal));
        Assert.All(failed.Values, file => Assert.StartsWith(CodeGraphResolvers.Failed, file.Tag, StringComparison.Ordinal));

        tree.Files.Unlistable.Clear();
        tree.Edit("Other/Other.cs", Other + "// moved\n");
        var bound = await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));
        var whole = await tree.BindAsync();

        Assert.Equal([("judged", CSharpResolver.WholeOtherTree)], tree.Wholes);
        Assert.Equal(["App/App.cs", "Lib/Lib.cs", "Other/Other.cs"], bound.Keys.Order(StringComparer.Ordinal));
        Assert.All(bound, file => Assert.Same(file.Value.Extract, whole[file.Key].Extract));
    }

    /// <summary>
    /// A bind of another tree - one whose sync stopped once its resolvers' records were written, before the graph's manifest
    /// named that tree - leaves the index standing for that tree (<see cref="CSharpTreeIndex.Tree"/>): the change then put back
    /// exactly, a whole judgement of the tree, in the same process and in one begun again, judges it moved, for the records that
    /// bind kept of what its builds read then are not what the link standing on the tree was made from
    /// (<see cref="CodeGraphJudgement.KeptOfAnother"/>); and the units a comparison of the tree tells are read off no index of
    /// another tree, published or on disk: a file the graph holds is named by its own ids, seeing what may be, and one the
    /// change adds is untold. Once a bind of the tree as it stands writes its index, nothing moved. Red where a
    /// whole judgement takes records whose index stands for another tree for this one's, and where the units are read off one.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWholeJudgementOfATreeWhoseIndexStandsForAnother_JudgesItMoved_AndTellsNoUnitsByIt(bool restarted)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var standing = tree.Index().Tree;
        var told = (await tree.UnitsOfAsync())("App/App.cs");
        tree.Put("notes.txt", "moved\n");
        await tree.BindAsync();
        tree.Remove("notes.txt");

        // The premise: the tree's records are as they stood and nothing moved for them, but the index stands for the tree with
        // the change, and the units were told by the bind of the tree as it stands again.
        Assert.NotEqual(standing, tree.Index().Tree);
        Assert.NotNull(told.Sees);
        Assert.Null(told.Untold);

        if (restarted)
        {
            tree.Restart();
        }

        var units = await tree.UnitsOfAsync("App/Added.cs");
        var held = units("App/App.cs");
        var added = units("App/Added.cs");

        // A file the graph holds is named by the units its own ids are named under, the graph's; what it sees is what the
        // records' builds say, untold where the index stands for another tree. A file the change adds is what the records'
        // builds say alone: untold where its project has none of this tree.
        Assert.Equal(told.Names, held.Names);
        Assert.Null(held.Untold);
        Assert.Null(held.Sees);
        Assert.Equal([], added.Names);
        Assert.Equal("the project 'App/App.csproj' holds it in its folder, and has no record of what its build compiles: no sync has read it", added.Untold);
        Assert.Null(added.Sees);
        Assert.True(await tree.MovedAsync());

        await tree.BindAsync();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Another process's bind of the tree's place - of another tree, whose sync stopped before the graph's manifest named it,
    /// the change then put back - wrote the index and the records this process's judgement reads - whole, or as lines of the
    /// journal this process named, binding by its change - while this process still holds the index its own last bind left,
    /// standing for the tree as it stands again: the judgement - whole, or by a change of the entries this process's last bind
    /// left - takes the index the records on disk go with, never the one it holds, and judges the tree moved
    /// (<see cref="CodeGraphJudgement.KeptOfAnother"/>), a judgement by the change judging it whole first
    /// (<see cref="CSharpResolver.WholeOtherTree"/>); once this process binds the tree again, nothing moved. Red where a
    /// judgement takes the index this process holds for the one the records on disk go with, whichever way the other process
    /// wrote it.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task AJudgementAfterAnotherProcessBoundAnotherTree_JudgesByTheIndexTheRecordsOnDiskGoWith_NeverTheOneItHolds(bool elsewhereByChange, bool byChange)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var standing = tree.Index().Tree;
        tree.Put("notes.txt", "moved\n");
        await tree.BindElsewhereAsync(elsewhereByChange ? new HashSet<string>(["notes.txt"], StringComparer.Ordinal) : null);
        tree.Remove("notes.txt");

        // The premise, read as another process reads it, so nothing this one's store holds moves: this process holds the index
        // its own bind left, of the tree as it stands again; the index on disk, which the other process wrote before its
        // records, stands for the other tree; and the other process bound by its change, or whole, as asked.
        Assert.True(tree.Resolver.Holds(temp.Combine("resolved")));
        Assert.NotEqual(standing, tree.IndexElsewhere().Tree);
        Assert.Empty(tree.Wholes);

        List<(string What, string Why)> wholes = byChange ? [("judged", CSharpResolver.WholeOtherTree)] : [];

        Assert.True(byChange ? await tree.MovedAsync(new HashSet<string>(["notes.txt"], StringComparer.Ordinal)) : await tree.MovedAsync());
        Assert.Equal(wholes, tree.Wholes);

        await tree.BindAsync();

        Assert.Equal(standing, tree.Index().Tree);
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Two processes' binds of one place never overlap (<see cref="OrchestrationStore.HoldGraphResolvedAsync"/>): another
    /// process's bind of another tree holds the place from before its first writing of the tree's index, and stops once it
    /// kept its first project's record; this process's bind of the tree as it stands, asked meanwhile, waits for it, writes
    /// nothing of the place while it waits - neither a record nor the tree's index, whose last writing on disk is the other's
    /// still - and binds once the other let go - so the index on disk stands for the tree this process bound, every record
    /// written after the other's, and a process begun again finds nothing moved. Red where a bind writes the place while
    /// another process's bind of it is under way.
    /// </summary>
    [Fact]
    public async Task TwoProcessesBindsOfOnePlace_NeverOverlap_TheSecondWaitsForTheFirstToLetGo()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var standing = tree.Index().Tree;
        var records = temp.Combine("resolved", "projects");
        using var resume = new ManualResetEventSlim();
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var making = 0;

        // The other process's bind waits as it is about to keep its first record, its index written, and stops as it is about
        // to keep its second; every record after those is this process's.
        tree.Files.StopsMaking = path =>
        {
            if (path != records)
            {
                return false;
            }

            var made = Interlocked.Increment(ref making);

            if (made == 1)
            {
                paused.SetResult();
                resume.Wait(TestContext.Current.CancellationToken);
            }

            return made == 2;
        };
        tree.Put("notes.txt", "moved\n");
        var elsewhere = Task.Run(() => tree.BindElsewhereAsync(), TestContext.Current.CancellationToken);
        Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> binding;

        try
        {
            Assert.Same(paused.Task, await Task.WhenAny(paused.Task, elsewhere));
            tree.Remove("notes.txt");
            var place = temp.Combine("resolved");
            var watching = tree.StoreElsewhere();
            _ = watching.ReadGraphResolvedJournaled<CSharpTreeIndex, CSharpTreeIndexChange>(CSharpResolver.IndexFile(place), CSharpResolver.IndexJournal(place), CSharpTreeIndex.What, out var others);
            var waits = MachineWideHold.WaitBegins(OrchestrationStore.GraphResolvedLock(place));
            binding = tree.BindAsync();

            // This process's bind met the other's hold of the place and waits for it, no record of its own kept meanwhile, and
            // the last writing of the tree's index on disk the other's still.
            Assert.Same(waits, await Task.WhenAny(waits, binding));
            Assert.Equal(1, Volatile.Read(ref making));
            Assert.NotNull(others.Writing);
            Assert.True(watching.GraphResolvedStill(CSharpResolver.IndexFile(place), CSharpResolver.IndexJournal(place), CSharpTreeIndex.What, others));
        }
        finally
        {
            resume.Set();
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() => elsewhere);
        await binding;

        Assert.Equal(4, Volatile.Read(ref making));
        Assert.Equal(standing, tree.Index().Tree);

        tree.Files.StopsMaking = null;
        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Another process's whole bind of another tree - a project of it referencing a package, and a file below its folder, that
    /// this process's tree does not hold, its sync stopped before the graph's manifest named it, the tree then put back - that
    /// lands between this process's judgement of the tree, by a change or whole, and its bind: the bind, once it holds the
    /// place, finds the tree's index no longer as its judgement went by it (<see cref="OrchestrationStore.GraphResolvedStill"/>)
    /// and judges the tree again under the hold - a judgement by a change judged whole, why told
    /// (<see cref="CSharpResolver.WholeOtherTree"/>) - and prepares the project that judgement reads again, its restore no
    /// longer the one it stands as (<see cref="CodeGraphResolveRequest.PrepareAsync"/>), so every record on disk is this
    /// process's bind's, the other's record of that project made again, and a process begun again finds nothing moved. Red
    /// where a bind by a change acts on a judgement made before another's bind landed, or a project the judgement under the
    /// hold reads again is read unprepared.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherProcesssBindBetweenAJudgementAndItsBind_IsFoundUnderTheHold_AndTheTreeJudgedAgain(bool byChange)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var record = CSharpResolver.RecordFile(temp.Combine("resolved"), "Other/Other.csproj");
        IReadOnlySet<string>? changed = byChange ? new HashSet<string>(["App/App.cs"], StringComparer.Ordinal) : null;
        tree.Edit("App/App.cs", Plain + "// moved\n");
        var preparation = tree.Preparation();
        _ = changed is null ? await tree.MovedAsync(preparation) : await tree.MovedAsync(changed, preparation);

        // The premise: this process judged the tree as it stands - by the change over what it holds, or whole - and the other
        // process's bind, landing after that judgement, restored Other with a package and kept a record of it that names the
        // file this tree does not hold.
        tree.Add(Project("Other", Other, packages: ["Shop.Generators"]));
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace Other;\npublic static class Made { }\n"));
        tree.Edit("Other/Extra.cs", "namespace Other;\npublic static class Extra { }\n");
        await tree.BindElsewhereAsync();
        tree.Add(Project("Other", Other));
        tree.Remove("Other/Extra.cs");
        Assert.Contains("Extra.cs", File.ReadAllText(record), StringComparison.Ordinal);
        Assert.Empty(tree.Wholes);
        var started = tree.Build.Started.Count;

        await tree.BindAsync(preparation, changed: changed);

        List<(string What, string Why)> wholes = byChange ? [("bound", CSharpResolver.WholeOtherTree)] : [];
        Assert.Equal(wholes, tree.Wholes);
        Assert.Equal([temp.Combine("Other", "Other.csproj")], tree.Build.Started.Skip(started).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));
        Assert.DoesNotContain("Extra.cs", File.ReadAllText(record), StringComparison.Ordinal);

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Another process's bind of another tree - an additional file its project's generators read moved, so they write again -
    /// under way as this process's judgement of the tree reads the tree's index: the other's first writing of the index,
    /// standing for no tree (<see cref="CSharpTreeIndex.Tree"/>), is read, with the records beside it, this process's still;
    /// the other then keeps its records, what its generators wrote on disk already, and stops before it writes the index
    /// again. The bind, once it holds the place, finds the index as its judgement went by it, yet that index stood for no
    /// tree, which no writing vouches the records read beside it by, so it judges the tree again under the hold - the other's
    /// record read, what its generators wrote from no longer the tree's - and runs them again: what they wrote is this tree's,
    /// never the other's, and a process begun again finds nothing moved. Red where a bind takes a judgement that went by an
    /// index standing for no tree as still, binding against what the other's generators wrote.
    /// </summary>
    [Fact]
    public async Task AnotherProcesssBindUnderWayAsAJudgementReadsTheIndex_StoppedOnceItKeptRecords_IsFoundUnderTheHold_AndTheTreeJudgedAgain()
    {
        const string Ours = "namespace App;\npublic static class Made { }\n";
        const string Theirs = "namespace App;\npublic static class Made { public const int Two = 2; }\n";
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain, packages: ["Shop.Generators"], additional: ["Shared/words.txt"]), Project("Other", Other)]);
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", Ours));
        tree.Put("Shared/words.txt", "one\n");
        await tree.BindAsync();
        var standing = tree.Index().Tree;
        var (place, records) = (temp.Combine("resolved"), temp.Combine("resolved", "projects"));
        using var resume = new ManualResetEventSlim();
        var paused = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var kept = 0;

        string Made() => Assert.Single(Directory.GetFiles(temp.Combine("resolved", "generated"), "Made.g.cs", SearchOption.AllDirectories));

        // The other process's bind waits as it is about to keep its first record - the index written standing for no tree, what
        // its generators wrote on disk - keeps its records once let go, and stops as it is about to write the index again.
        tree.Files.StopsMaking = path =>
        {
            if (path == records && Interlocked.Increment(ref kept) == 1)
            {
                paused.SetResult();
                resume.Wait(TestContext.Current.CancellationToken);
            }

            return path == place && resume.IsSet;
        };
        tree.Put("Shared/words.txt", "two\n");
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", Theirs));
        var elsewhere = Task.Run(() => tree.BindElsewhereAsync(), TestContext.Current.CancellationToken);
        var preparation = tree.Preparation();

        try
        {
            Assert.Same(paused.Task, await Task.WhenAny(paused.Task, elsewhere));

            // This process judges the tree as it stands again: the index it reads is the other's, standing for no tree, and the
            // records beside it this process's.
            tree.Put("Shared/words.txt", "one\n");
            tree.Build.Generator("Shop.Generators", ("Made.g.cs", Ours));
            Assert.Null(tree.IndexElsewhere().Tree);
            _ = await tree.MovedAsync(preparation);
        }
        finally
        {
            resume.Set();
        }

        await Assert.ThrowsAsync<OperationCanceledException>(() => elsewhere);
        tree.Files.StopsMaking = null;

        // The premise: the other kept its records and stopped, what its generators wrote on disk, the index standing for no tree.
        Assert.Equal(Theirs, File.ReadAllText(Made()));
        Assert.Null(tree.IndexElsewhere().Tree);

        await tree.BindAsync(preparation);

        Assert.Equal(Ours, File.ReadAllText(Made()));
        Assert.Equal(standing, tree.Index().Tree);
        Assert.Empty(tree.Wholes);

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Another process's restore of a project - for its own project file - that lands after this process's sync prepared the
    /// project and before its bind holds the place: the answer the sync kept of the project stood on files that moved since
    /// (<see cref="IResolverPreparationEntry.StandingAsync"/>), so the bind, once it holds the place, prepares the project
    /// again as the service prepares a judgement's (<see cref="CodeGraphResolveRequest.JudgedAsync"/>) - its restore no longer
    /// the one it stands as - and reads it so, never the other's restore; a process begun again finds nothing moved. Red where
    /// a kept answer is given back however its project's files moved since, or the bind takes the projects prepared before its
    /// hold as they were.
    /// </summary>
    [Fact]
    public async Task AnotherProcesssRestoreBetweenASyncsPreparationAndItsBindsHold_IsFoundUnderTheHold_AndTheProjectPreparedAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var (place, other) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"));
        var before = tree.Build.Started.Count;

        // This process's tree: Other references a package, so its sync restores it before its bind.
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace Other;\npublic static class Made { }\n"));
        tree.Add(Project("Other", Other, packages: ["Shop.Generators"]));
        var waits = MachineWideHold.WaitBegins(OrchestrationStore.GraphResolvedLock(place));
        Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> binding;
        int started;

        using (await tree.StoreElsewhere().HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken))
        {
            binding = tree.BindAsync();
            Assert.Same(waits, await Task.WhenAny(waits, binding));
            Assert.Equal([other], tree.Build.Started.Skip(before).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));

            // Another process restores Other for its own project file, which references no package, while this process's bind
            // waits for the place; this process's project file stands again after it.
            tree.Add(Project("Other", Other));
            var elsewhere = new CSharpResolver(tree.Build, tree.Files, tree.StoreElsewhere(), TestHost.System, []).Preparation;
            Assert.NotNull(await new ResolverPreparation(tree.Build).PrepareAsync(elsewhere, other, temp.Path, TestContext.Current.CancellationToken));
            tree.Add(Project("Other", Other, packages: ["Shop.Generators"]));
            started = tree.Build.Started.Count;
        }

        await binding;

        Assert.Equal([other], tree.Build.Started.Skip(started).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Another process's restore of a project - as its project file stands, a floating version resolved anew - that lands after
    /// this process's sync prepared the project and before its bind holds the place, leaving it ready with other assets: the
    /// answer the sync kept of the project stood on files that moved since (<see cref="IResolverPreparationEntry.StandingAsync"/>),
    /// so the bind, once it holds the place, asks it again, finds it ready and runs nothing, and reads again what its restore
    /// wrote outside the tree (<see cref="CodeGraphResolveRequest.JudgedAsync"/>) - whether this sync's preparation restored it,
    /// its record then saying that restore, or found it ready - so its record is keyed by the assets as they stand, and a
    /// process begun again finds nothing moved. Red where the bind reads again only where an answer it is handed names what
    /// ran, or a restore this sync ran is no longer said of the project once another process's left it ready.
    /// </summary>
    /// <param name="restoredBefore">Whether this sync's preparation restored the project before its bind, rather than finding it ready.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnotherProcesssRestoreLeavingAProjectReadyWithOtherAssets_BetweenASyncsPreparationAndItsBindsHold_IsReadAgainUnderTheHold(bool restoredBefore)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var (place, other, assets) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"), temp.Combine("Other", "obj", "project.assets.json"));
        var before = tree.Build.Started.Count;

        // This process's tree: Other references a package, which its sync restores before its bind - or names another C#
        // version, the restore it has holding as its project file stands.
        tree.Add(restoredBefore ? Project("Other", Other, packages: ["System.CommandLine"]) : Project("Other", Other) with { LangVersion = "latest" });
        var waits = MachineWideHold.WaitBegins(OrchestrationStore.GraphResolvedLock(place));
        string[] restored = restoredBefore ? [other] : [];
        Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> binding;
        int started;

        using (await tree.StoreElsewhere().HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken))
        {
            binding = tree.BindAsync();
            Assert.Same(waits, await Task.WhenAny(waits, binding));
            Assert.Equal(restored, tree.Build.Started.Skip(before).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));

            // Another process restores Other as its project file stands while this process's bind waits for the place: what
            // the assets hold resolved anew, the project ready.
            File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n");
            started = tree.Build.Started.Count;
        }

        await binding;

        Assert.DoesNotContain(tree.Build.Started.Skip(started), Restores);
        var prepared = tree.Store.ReadGraphResolved<CSharpProjectRecord>(CSharpResolver.RecordFile(place, "Other/Other.csproj"), CSharpProjectRecord.What)!.Prepared;

        if (restoredBefore)
        {
            Assert.Null(Assert.IsType<ResolverPrepared.Ran>(prepared).Failed);
        }
        else
        {
            Assert.Null(prepared);
        }

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// This sync's restore of a project failing before its bind, and another process's restore of it leaving it ready while the
    /// bind waits for the place: under the hold what the project's readiness stands on moved, so it is asked again and found
    /// ready, and the failed answer - whose doubt the project being ready no longer stands for - is none
    /// (<see cref="ResolverPreparation.PrepareAsync"/>): its record holds no preparation and its files are read, never said
    /// unrestored. Red where a failed answer is still given once the project is ready.
    /// </summary>
    [Fact]
    public async Task ThisSyncsFailedRestore_ThenAnotherProcesssRestoreLeavingTheProjectReadyBeforeTheBindsHold_IsNone_AndTheProjectRead()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var (place, other) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"));
        var before = tree.Build.Started.Count;

        // This process's tree: Other references a package, and its sync's restore of it before its bind fails.
        tree.Build.Fail(other, MsbuildStep.Restore, "error NU1301: Unable to load the service index for source");
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace Other;\npublic static class Made { }\n"));
        tree.Add(Project("Other", Other, packages: ["Shop.Generators"]));
        var waits = MachineWideHold.WaitBegins(OrchestrationStore.GraphResolvedLock(place));
        Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> binding;

        using (await tree.StoreElsewhere().HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken))
        {
            binding = tree.BindAsync();
            Assert.Same(waits, await Task.WhenAny(waits, binding));
            Assert.Equal([other], tree.Build.Started.Skip(before).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));

            // Another process restores Other, its feed answering it, while this process's bind waits for the place.
            tree.Build.Unanswer(other, MsbuildStep.Restore);
            var elsewhere = new CSharpResolver(tree.Build, tree.Files, tree.StoreElsewhere(), TestHost.System, []).Preparation;
            Assert.Null(Assert.IsType<ResolverPrepared.Ran>(await new ResolverPreparation(tree.Build).PrepareAsync(elsewhere, other, temp.Path, TestContext.Current.CancellationToken)).Failed);
        }

        await binding;

        var record = tree.Store.ReadGraphResolved<CSharpProjectRecord>(CSharpResolver.RecordFile(place, "Other/Other.csproj"), CSharpProjectRecord.What)!;
        Assert.Null(record.Prepared);
        Assert.Null(record.Read.Why);
        Assert.NotEmpty(record.Read.Builds);
    }

    /// <summary>
    /// Another process's restore of a project that lands after a sync judged its tree and before that sync's bind prepares the
    /// project - the sync's preparation keeping an answer of it from an earlier bind of the same sync, which found it ready -
    /// leaving it ready with other assets: the judgement the bind takes read the assets as they were, so the bind reads again
    /// what the restore wrote outside the tree though nothing its preparation under its hold asks again moved since the one
    /// before it (<see cref="CodeGraphResolveRequest.JudgedAsync"/>), and a process begun again finds nothing moved. Red where
    /// the bind is told only what its preparation under its hold found moved.
    /// </summary>
    [Fact]
    public async Task AnotherProcesssRestoreBetweenASyncsJudgementAndItsBindsPreparation_OfAProjectAnEarlierBindOfTheSyncFoundReady_IsReadAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var assets = temp.Combine("Other", "obj", "project.assets.json");
        var preparation = tree.Preparation();

        // The sync's first bind finds Other ready as its project file stands, and its preparation keeps that.
        tree.Add(Project("Other", Other) with { LangVersion = "latest" });
        await tree.BindAsync(preparation);

        // Other moves again and the sync judges its tree; another process restores Other then, what the assets hold resolved
        // anew, the project ready.
        tree.Add(Project("Other", Other) with { LangVersion = "preview" });
        Assert.True(await tree.MovedAsync(preparation));
        File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n");
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation);

        Assert.DoesNotContain(tree.Build.Started.Skip(before), Restores);

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Another process's restore of a project that lands after a sync judged its tree and before that sync's bind first
    /// prepares the project - no earlier bind of the sync asked of it, so its preparation keeps no answer of it that could be
    /// dropped - leaving it ready with other assets: what the judgement read of the project's restore is held to disk under the
    /// bind's hold (<c>CSharpResolver.RestoreMoved</c>), so the bind reads again what the restore wrote outside the tree though
    /// its preparation ran nothing, and a process begun again finds nothing moved. Red where whether it moved is told by an
    /// answer the preparation kept alone.
    /// </summary>
    [Fact]
    public async Task AnotherProcesssRestoreBetweenASyncsJudgementAndItsBindsFirstPreparationOfAProject_IsReadAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var assets = temp.Combine("Other", "obj", "project.assets.json");
        var preparation = tree.Preparation();

        // Other moves and the sync judges its tree, reading Other's assets as they are; another process restores Other then,
        // what the assets hold resolved anew, the project ready.
        tree.Add(Project("Other", Other) with { LangVersion = "latest" });
        Assert.True(await tree.MovedAsync(preparation));
        File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n");
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation);

        Assert.DoesNotContain(tree.Build.Started.Skip(before), Restores);

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A process begun again syncing by its change a project whose record does not read: its judgement by the change stamps
    /// every input the tree's index holds - the project's assets among them - though it reads no record of the project, so
    /// when another process's restore of it lands after the judgement and before the bind, leaving it ready with other assets,
    /// what the bind reads of that restore as it asks the project is read as it stands, never as the judgement read it: its
    /// new record is keyed by the assets as they stand, and a process begun again finds nothing moved. Red where only what a
    /// record the judgement read names is held to disk.
    /// </summary>
    [Fact]
    public async Task AnotherProcesssRestoreAfterAJudgementByAChange_OfAProjectWhoseRecordDoesNotRead_IsReadAsItStands()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var assets = temp.Combine("Other", "obj", "project.assets.json");
        File.WriteAllText(CSharpResolver.RecordFile(temp.Combine("resolved"), "Other/Other.csproj"), "not a record\n");
        tree.Restart();
        var preparation = tree.Preparation();
        var changed = new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" };
        tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "\n");

        // The process's judgement by the change reads Other's assets as they are; another process restores Other then, what
        // the assets hold resolved anew, the project ready.
        Assert.True(await tree.MovedAsync(changed, preparation));
        File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n");
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation, changed: changed);

        // The premise: the tree was judged by its change, which stamped Other's assets.
        Assert.DoesNotContain(tree.Wholes, whole => whole.What == "judged");
        Assert.DoesNotContain(tree.Build.Started.Skip(before), Restores);

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A bind by a change that comes to read a project its judgement did not name - its record, which another project the
    /// change reaches references, does not read, so the bind falls back to every project - and restores it there, something
    /// having taken what its restore wrote away after the judgement: what its restore writes is read as it stands as the
    /// project is asked, never as the judgement's stamps of the tree's index read it, so its record is keyed by the assets
    /// that restore wrote, and a process begun again finds nothing moved. Red where what a restore the bind runs wrote is
    /// read as the judgement read it.
    /// </summary>
    [Fact]
    public async Task ARestoreABindByAChangeRunsOfAProjectItsJudgementDidNotName_IsReadAsItStands()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain, references: ["Other"]), Project("Other", Other)]);
        await tree.BindAsync();
        var (place, other, obj) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"), temp.Combine("Other", "obj"));

        // Another process restores Other, what the assets hold resolved anew, the project ready; the next sync keeps that.
        File.WriteAllText(Path.Combine(obj, "project.assets.json"), "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n");
        await tree.BindAsync();
        File.WriteAllText(CSharpResolver.RecordFile(place, "Other/Other.csproj"), "not a record\n");
        tree.Restart();
        var preparation = tree.Preparation();
        var changed = new HashSet<string>(StringComparer.Ordinal) { "App/App.cs" };
        tree.Edit("App/App.cs", tree.Text("App/App.cs") + "\n");

        // The process's judgement by the change reads Other's assets as they are; then the props file Other's restore wrote is
        // taken away, so Other is not ready.
        _ = await tree.MovedAsync(changed, preparation);
        File.Delete(Path.Combine(obj, "Other.csproj" + CSharpSdkReads.PropsEnding));
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation, changed: changed);

        // The premise: the bind came to Other only as it fell back to every project, and restored it there.
        Assert.Contains(("bound", CSharpResolver.WholeUnread), tree.Wholes);
        Assert.Equal([other], tree.Build.Started.Skip(before).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// Another process's restore of a project that lands after a sync judged its tree and before that sync's bind, rewriting
    /// only the props file it writes for the build to import - which the project's evaluation imports, so the judgement read
    /// it by its content - the assets byte for byte as they were and the project ready: under the bind's hold what the
    /// judgement read of the restore is held to disk whole (<see cref="CSharpPreparation.Outputs"/>), so the bind reads it
    /// again and runs no restore, and a process begun again finds nothing moved. Red where only the assets are held.
    /// </summary>
    [Fact]
    public async Task AnotherProcesssRestoreRewritingOnlyThePropsFile_BetweenASyncsJudgementAndItsBind_IsReadAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Build.SdkPropsMore = "  <Import Project=\"$(MSBuildProjectDirectory)/obj/Other.csproj.nuget.g.props\" />\n";
        await tree.BindAsync();
        var (assets, props) = (temp.Combine("Other", "obj", "project.assets.json"), temp.Combine("Other", "obj", "Other.csproj" + CSharpSdkReads.PropsEnding));
        var preparation = tree.Preparation();

        // The premise: Other's evaluation imports the props file, so what its record is keyed by reads it by its content.
        Assert.Contains(
            Path.GetFullPath(props),
            Directory.GetFiles(temp.Combine("resolved", "projects"))
                .Select(file => JsonStateFile.Read<CSharpProjectRecord>(tree.Files, file))
                .OfType<CSharpProjectRecord>()
                .Where(record => record.Project.EndsWith("Other.csproj", StringComparison.Ordinal))
                .SelectMany(record => record.Read.Builds)
                .SelectMany(build => build?.ItemTypes?.Imports ?? [])
                .Select(Path.GetFullPath));

        // Other moves and the sync judges its tree, reading the props file Other's evaluation imports as it is; another
        // process restores Other then, the props file written anew, the assets as they were, the project ready.
        tree.Add(Project("Other", Other) with { LangVersion = "latest" });
        Assert.True(await tree.MovedAsync(preparation));
        var were = File.ReadAllBytes(assets);
        File.WriteAllText(props, "<Project>\n  <PropertyGroup>\n    <_RowRestored>elsewhere</_RowRestored>\n  </PropertyGroup>\n</Project>\n");
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation);

        Assert.DoesNotContain(tree.Build.Started.Skip(before), Restores);

        // The premise: the assets are as they were.
        Assert.Equal(were, File.ReadAllBytes(assets));

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A process begun again syncing by its change a project whose record does not read, another process's restore of it
    /// landing while the bind asks it - after its evaluation, before its key is made: what its restore wrote is read before the
    /// project is asked, never after, so its key stands for the restore its answer saw, the project is asked once, and the
    /// next sync finds it moved and asks it again. Red where its key is read after the ask: it would stand for a restore the
    /// answer never saw, which no later sync would ask it again for.
    /// </summary>
    [Fact]
    public async Task AnotherProcesssRestoreLandingWhileTheBindAsksAProject_IsFoundMovedByTheNextSync()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var (other, assets) = (temp.Combine("Other", "Other.csproj"), temp.Combine("Other", "obj", "project.assets.json"));
        File.WriteAllText(CSharpResolver.RecordFile(temp.Combine("resolved"), "Other/Other.csproj"), "not a record\n");
        tree.Restart();
        var preparation = tree.Preparation();
        var changed = new HashSet<string>(StringComparer.Ordinal) { "Other/Other.cs" };
        tree.Edit("Other/Other.cs", tree.Text("Other/Other.cs") + "\n");
        Assert.True(await tree.MovedAsync(changed, preparation));

        // Another process restores Other as the bind's design-time build of it answers: what the assets hold resolved anew.
        tree.Build.Then(other, MsbuildStep.CommandLine, () => File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n"));
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation, changed: changed);

        // The premise: the bind asked Other's design-time build once, and restored nothing.
        Assert.Single(tree.Build.Started.Skip(before), request => MsbuildDouble.Given(request) is ["msbuild", var path, ..] && string.Equals(Path.GetFullPath(path), Path.GetFullPath(other), StringComparison.Ordinal) && request.Arguments.Contains("-t:Compile"));
        Assert.DoesNotContain(tree.Build.Started.Skip(before), Restores);

        tree.Restart();

        Assert.True(await tree.MovedAsync());
    }

    /// <summary>
    /// Two projects of one folder, whose restores write one folder - its assets and its cache shared - both asked by one bind,
    /// neither's record reading, another process's restore landing as the first asked answers: each is keyed only once both
    /// are asked, so what the first read of their restore before its ask is never read again for the second, and the first's
    /// key is the read its own ask came after - none of the assets is opened between the two asks. Red where the second's read
    /// before its ask reads again what the first read, keying the first by a restore its answer never saw.
    /// </summary>
    [Fact]
    public async Task TwoProjectsWhoseRestoresWriteOneFolder_AskedByOneBind_KeyTheFirstByTheReadBeforeItsOwnAsk()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Other", Other), Project("Second", Plain) with { Folder = "Other" }]);
        await tree.BindAsync();
        var (place, other, second) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"), temp.Combine("Other", "Second.csproj"));
        var assets = Path.GetFullPath(temp.Combine("Other", "obj", "project.assets.json"));
        File.WriteAllText(CSharpResolver.RecordFile(place, "Other/Other.csproj"), "not a record\n");
        File.WriteAllText(CSharpResolver.RecordFile(place, "Other/Second.csproj"), "not a record\n");
        tree.Restart();
        var preparation = tree.Preparation();
        Assert.True(await tree.MovedAsync(preparation));

        // Another process restores the folder as the bind's design-time build of the first project asked answers - what the
        // assets hold resolved anew - and what is opened of the assets after it is counted as the second's answers.
        int? landed = null;
        var opened = -1;

        void Answered()
        {
            if (landed is not { } from)
            {
                File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n");
                landed = tree.Files.Opens.Count;
            }
            else
            {
                opened = tree.Files.Opens.Skip(from).Count(path => string.Equals(Path.GetFullPath(path), assets, StringComparison.Ordinal));
            }
        }

        tree.Build.Then(other, MsbuildStep.CommandLine, Answered);
        tree.Build.Then(second, MsbuildStep.CommandLine, Answered);
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation);

        // The premise: the bind asked each project's design-time build once.
        int Compiled(string project) => tree.Build.Started.Skip(before).Count(request => MsbuildDouble.Given(request) is ["msbuild", var path, ..] && string.Equals(Path.GetFullPath(path), Path.GetFullPath(project), StringComparison.Ordinal) && request.Arguments.Contains("-t:Compile"));
        Assert.Equal((1, 1), (Compiled(other), Compiled(second)));

        Assert.Equal(0, opened);
    }

    /// <summary>
    /// Two projects of one name in two folders whose builds keep their artifacts in one, so their restores write one folder:
    /// a bind by a change asks the first, which comes to write its assembly elsewhere, so the bind falls back to every project
    /// and asks the second - whose record does not read - in a turn of its own, its preparation restoring it there, another
    /// process's restore rewriting the assets as that restore ends. What the first read of their restore before its ask is
    /// never read again for the second in that later turn, so the first, recorded again as the writers' move changes its
    /// inputs, keeps the read its own ask came after, and a process begun again finds the restore moved. Red where each turn
    /// forgets what an earlier one read: the first would be recorded again by the assets as the second's restore left them,
    /// which its evaluation never saw and no later sync would ask it again for.
    /// </summary>
    [Fact]
    public async Task TwoProjectsWhoseRestoresWriteOneFolder_AskedInTwoTurnsOfOneBind_KeyTheFirstByTheReadBeforeItsOwnAsk()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Api", Chained("One")) with { Folder = "One", Artifacts = "art" }, Project("Api", Chained("Two")) with { Folder = "Two", Artifacts = "art" }]);
        await tree.BindAsync();
        var (one, two, assets) = (temp.Combine("One", "Api.csproj"), temp.Combine("Two", "Api.csproj"), temp.Combine("art", "obj", "Api", "project.assets.json"));

        // A file comes in the first's folder, which its build may read, so it is asked again - a change of its project file
        // would judge the tree whole (CSharpResolver.WholeEveryProject) - its build writing its assembly elsewhere, its restore
        // standing for it as it is - the assets of the one folder as the second's restore left them, for each names its own
        // project in them and another's would move what the second was bound by; the second's record does not read, and the
        // process begins again, so a bind reads that record from disk.
        tree.Put("One/notes.txt", "moved\n");
        tree.Build.Amends(one, arguments => arguments.Select(argument => argument.StartsWith("/out:", StringComparison.Ordinal) ? argument.Replace("Api.dll", "Api.Moved.dll", StringComparison.Ordinal) : argument));
        var resolved = File.ReadAllBytes(assets);
        MsbuildDouble.Restored(one);
        File.WriteAllBytes(assets, resolved);
        File.WriteAllText(CSharpResolver.RecordFile(temp.Combine("resolved"), "Two/Api.csproj"), "not a record\n");
        tree.Restart();
        var preparation = tree.Preparation();
        var changed = new HashSet<string>(StringComparer.Ordinal) { "One/notes.txt" };
        Assert.True(await tree.MovedAsync(changed, preparation));

        // The premise: the tree was judged by its change, which reaches the first alone.
        Assert.DoesNotContain(tree.Wholes, whole => whole.What == "judged");

        // Another process restores the folder as the second's restore ends: what the assets hold resolved anew.
        tree.Build.Then(two, MsbuildStep.Restore, () => File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n"));
        tree.Wholes.Clear();
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation, changed: changed);

        // The premise: the bind fell back to every project as the first came to write elsewhere, and restored the second
        // alone, there.
        Assert.Equal([("bound", CSharpResolver.WholeWriters)], tree.Wholes);
        Assert.Equal([two], tree.Build.Started.Skip(before).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Restart();

        Assert.True(await tree.MovedAsync());
    }

    /// <summary>
    /// Two projects of one name in two folders whose builds keep their artifacts in one, so their restores write one
    /// folder, and a third apart: a bind by a change asks the third, which comes to write its assembly where the first is
    /// given one by its path, so the bind falls back to every project and asks the second - whose record does not read - in
    /// a turn of its own, its restore standing for it as it is, another process's restore rewriting the assets as the bind
    /// asks whether it is ready; the first, whose record reads, the bind never asks. What the second read again of their
    /// restore before its ask stands for a restore the first's evaluation never saw, so the first is not recorded again by
    /// it as the writers' move would record it: left as it was, a process begun again finds the restore moved, and asks the
    /// first again. Red where every project whose inputs the writers' move changes is recorded again: the first would be
    /// keyed by the assets as the second's restore left them, which no later sync would ask it again for.
    /// </summary>
    [Fact]
    public async Task AProjectTheBindNeverAsks_WhoseRestoreAnotherReadAgainBeforeItsAsk_IsLeftAsItWas_AndFoundMovedByTheNextSync()
    {
        using var temp = new TempDirectory();

        // The assembly the first is given by its path is there, of no project's build, until the third comes to write it.
        var moved = temp.Combine("Other", "out", "Other.Moved.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.WriteAllBytes(moved, MsbuildDouble.Emit("Other", Other));
        using var tree = new Tree(temp, [Project("Api", Chained("One"), assemblies: [moved]) with { Folder = "One", Artifacts = "art" }, Project("Api", Chained("Two")) with { Folder = "Two", Artifacts = "art" }, Project("Other", Other)]);
        await tree.BindAsync();
        var (two, other, assets) = (temp.Combine("Two", "Api.csproj"), temp.Combine("Other", "Other.csproj"), temp.Combine("art", "obj", "Api", "project.assets.json"));

        // A file comes in the third's folder, which its build may read, so it is asked again - a change of its project file
        // would judge the tree whole (CSharpResolver.WholeEveryProject) - its build writing its assembly elsewhere, its restore
        // standing for it as it is; the second's record does not read, and the process begins again, so a bind reads that
        // record from disk.
        tree.Put("Other/notes.txt", "moved\n");
        tree.Build.Amends(other, arguments => arguments.Select(argument => argument.StartsWith("/out:", StringComparison.Ordinal) ? "/out:" + MsbuildDouble.Spelt(moved) : argument));
        MsbuildDouble.Restored(other);
        File.WriteAllText(CSharpResolver.RecordFile(temp.Combine("resolved"), "Two/Api.csproj"), "not a record\n");
        tree.Restart();
        var preparation = tree.Preparation();
        var changed = new HashSet<string>(StringComparer.Ordinal) { "Other/notes.txt" };
        Assert.True(await tree.MovedAsync(changed, preparation));

        // The premise: the tree was judged by its change, which reaches the third alone.
        Assert.DoesNotContain(tree.Wholes, whole => whole.What == "judged");

        // Another process restores the folder as the bind asks whether the second is ready: what the assets hold resolved anew.
        tree.Build.Then(two, MsbuildStep.RestoreGraph, () => File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n"));
        tree.Wholes.Clear();
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation, changed: changed);

        // The premise: the bind fell back to every project as the third came to write elsewhere, restored none - the second's
        // restore stands for it - asked the design-time build of the second, and of the first never.
        Assert.Equal([("bound", CSharpResolver.WholeWriters)], tree.Wholes);
        Assert.DoesNotContain(tree.Build.Started.Skip(before), Restores);
        Assert.Equal((1, 0), (DesignTimeBuilds(tree, before, two), DesignTimeBuilds(tree, before, temp.Combine("One", "Api.csproj"))));

        tree.Restart();

        Assert.True(await tree.MovedAsync());
    }

    /// <summary>
    /// Two projects of one name in two folders whose builds keep their artifacts in one, so their restores write one
    /// folder, judged whole - the tree's index gone - the second's record not reading: the bind asks the second alone, its
    /// restore standing for it as it is, another process's restore rewriting the assets as the bind asks whether it is
    /// ready, and the first, whose record reads, never. What the second read again of their restore before its ask moved
    /// since the judgement read it, so the first is left as it was, and the index - written anew - stamps the assets by the
    /// read the first's record was keyed by, never the read again: a sync by its change, of nothing, finds them moved and
    /// asks the first again. Red where the index stamps them as the read again found them: the first would stand keyed by a
    /// restore its evaluation never saw, which no sync by a change would ask it again for.
    /// </summary>
    [Fact]
    public async Task AProjectAWholeBindNeverAsks_WhoseRestoreAnotherReadAgainMoved_IsStampedByTheReadItWasKeyedBy_SoASyncByItsChangeFindsItMoved()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Api", Chained("One")) with { Folder = "One", Artifacts = "art" }, Project("Api", Chained("Two")) with { Folder = "Two", Artifacts = "art" }]);
        await tree.BindAsync();
        var (place, two, assets) = (temp.Combine("resolved"), temp.Combine("Two", "Api.csproj"), temp.Combine("art", "obj", "Api", "project.assets.json"));

        // The second's record does not read, the index is gone, and the process begins again: the tree is judged whole.
        File.WriteAllText(CSharpResolver.RecordFile(place, "Two/Api.csproj"), "not a record\n");
        tree.Restart();
        File.Delete(CSharpResolver.IndexFile(place));
        File.Delete(CSharpResolver.IndexJournal(place));
        var preparation = tree.Preparation();
        var changed = new HashSet<string>(StringComparer.Ordinal) { "Two/Api.csproj" };
        Assert.True(await tree.MovedAsync(changed, preparation));
        Assert.Equal([("judged", CSharpResolver.WholeNoIndex)], tree.Wholes);

        // Another process restores the folder as the bind asks whether the second is ready: what the assets hold resolved anew.
        tree.Build.Then(two, MsbuildStep.RestoreGraph, () => File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n"));
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation, changed: changed);

        // The premise: the bind restored none - the second's restore stands for it - asked the design-time build of the
        // second, and of the first never.
        Assert.DoesNotContain(tree.Build.Started.Skip(before), Restores);
        Assert.Equal((1, 0), (DesignTimeBuilds(tree, before, two), DesignTimeBuilds(tree, before, temp.Combine("One", "Api.csproj"))));

        tree.Restart();

        Assert.True(await tree.MovedAsync(new HashSet<string>(StringComparer.Ordinal)));
    }

    /// <summary>
    /// The set-up of a project the bind never asks whose restore another reads again before its ask - a bind by a change
    /// that falls back to every project as the third comes to write its assembly where the first is given one by its path,
    /// the second's record not reading - but with no restore landing since the judgement: what the second reads again of
    /// their restore is as the judgement read it, so it stands for no restore the first's evaluation never saw, and the
    /// first, whose inputs the writers' move changes, is recorded again by that move - its record rewritten, its
    /// design-time build never asked. Red where every output read again leaves the project unrecorded, moved or not: the
    /// first would stand on a record the writers' move left stale.
    /// </summary>
    [Fact]
    public async Task AProjectTheBindNeverAsks_WhoseRestoreAnotherReadAgainAsTheJudgementReadIt_IsRecordedAgainByTheWritersMove()
    {
        using var temp = new TempDirectory();

        // The assembly the first is given by its path is there, of no project's build, until the third comes to write it.
        var moved = temp.Combine("Other", "out", "Other.Moved.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(moved)!);
        File.WriteAllBytes(moved, MsbuildDouble.Emit("Other", Other));
        using var tree = new Tree(temp, [Project("Api", Chained("One"), assemblies: [moved]) with { Folder = "One", Artifacts = "art" }, Project("Api", Chained("Two")) with { Folder = "Two", Artifacts = "art" }, Project("Other", Other)]);
        await tree.BindAsync();
        var (place, two, other) = (temp.Combine("resolved"), temp.Combine("Two", "Api.csproj"), temp.Combine("Other", "Other.csproj"));

        // A file comes in the third's folder, which its build may read, so it is asked again - a change of its project file
        // would judge the tree whole (CSharpResolver.WholeEveryProject) - its build writing its assembly elsewhere, its restore
        // standing for it as it is; the second's record does not read, and the process begins again, so a bind reads that
        // record from disk.
        tree.Put("Other/notes.txt", "moved\n");
        tree.Build.Amends(other, arguments => arguments.Select(argument => argument.StartsWith("/out:", StringComparison.Ordinal) ? "/out:" + MsbuildDouble.Spelt(moved) : argument));
        MsbuildDouble.Restored(other);
        File.WriteAllText(CSharpResolver.RecordFile(place, "Two/Api.csproj"), "not a record\n");
        tree.Restart();
        var preparation = tree.Preparation();
        var changed = new HashSet<string>(StringComparer.Ordinal) { "Other/notes.txt" };
        Assert.True(await tree.MovedAsync(changed, preparation));
        var first = Inputs();
        tree.Wholes.Clear();
        var before = tree.Build.Started.Count;

        await tree.BindAsync(preparation, changed: changed);

        // The premise: the bind fell back to every project as the third came to write elsewhere, restored none - the second's
        // restore stands for it - asked the design-time build of the second, and of the first never.
        Assert.Equal([("bound", CSharpResolver.WholeWriters)], tree.Wholes);
        Assert.DoesNotContain(tree.Build.Started.Skip(before), Restores);
        Assert.Equal((1, 0), (DesignTimeBuilds(tree, before, two), DesignTimeBuilds(tree, before, temp.Combine("One", "Api.csproj"))));

        // What its record says its evaluation read, which the writers' move changes: what else the record holds - what its
        // generators wrote, the metadata emitted of it - a bind of every project may make again whether it records it or not.
        Assert.NotEqual(first, Inputs());

        string Inputs() => tree.Store.ReadGraphResolved<CSharpProjectRecord>(CSharpResolver.RecordFile(place, "One/Api.csproj"), CSharpProjectRecord.What)!.Inputs;
    }

    /// <summary>
    /// A bind by a change of a project whose record reads and names the assets its build names, nothing of its restore moved:
    /// the assets are read three times in the bind and no more - twice for what the project's readiness stands on, as the
    /// sync prepares it before the bind and again under its hold (<see cref="CSharpPreparation.StandingAsync"/>), and once as
    /// the hold holds what the judgement read of them to disk (<c>CSharpResolver.RestoreMoved</c>) - its key made of what the
    /// judgement read, never read again. Red where what the judgement read is read again whatever assets the record names.
    /// </summary>
    [Fact]
    public async Task ABindByAChangeOfAProjectNothingOfWhoseRestoreMoved_ReadsItsAssetsOnceUnderItsHoldForItsKey()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var assets = Path.GetFullPath(temp.Combine("Other", "obj", "project.assets.json"));
        var preparation = tree.Preparation();
        var changed = new HashSet<string>(StringComparer.Ordinal) { "Other/notes.txt" };

        // A file comes in Other's folder, which its build may read, so it is asked again: a change of its project file would
        // judge the tree whole (CSharpResolver.WholeEveryProject).
        tree.Put("Other/notes.txt", "moved\n");
        _ = await tree.MovedAsync(changed, preparation);
        var opened = tree.Files.Opens.Count;

        await tree.BindAsync(preparation, changed: changed);

        // The premise: the tree was judged by its change, which stamped Other's assets.
        Assert.DoesNotContain(tree.Wholes, whole => whole.What == "judged");
        Assert.Equal(3, tree.Files.Opens.Skip(opened).Count(path => string.Equals(Path.GetFullPath(path), assets, StringComparison.Ordinal)));
    }

    /// <summary>
    /// A project whose build names its assets file elsewhere at each ask of one bind - than its readiness named, then again
    /// once asked once more: what its restore wrote is read before each ask, and no read can be held to assets an ask names
    /// only after it, so the project is not read, saying both, and no key of it stands for a restore its answer never saw.
    /// Red where the second ask's answer is kept whatever assets it names.
    /// </summary>
    [Fact]
    public async Task AProjectWhoseBuildNamesItsAssetsElsewhereAtEachAsk_IsNotRead_SayingBoth()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var (place, other) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"));
        var (first, second) = (temp.Combine("a1", "obj", "Other", "project.assets.json"), temp.Combine("a2", "obj", "Other", "project.assets.json"));

        // Other comes to reference a package, so the sync restores it; another process then puts its assets elsewhere as the
        // restore ends, and elsewhere again once the bind's first ask of it has read its properties.
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace Other;\npublic static class Made { }\n"));
        tree.Add(Project("Other", Other, packages: ["Shop.Generators"]));
        var text = File.ReadAllText(other);
        void ElsewhereAt(string folder) => File.WriteAllText(other, text.Replace("  <PropertyGroup>\n", $"  <PropertyGroup>\n    <UseArtifactsOutput>true</UseArtifactsOutput>\n    <ArtifactsPath>$(MSBuildProjectDirectory)/../{folder}</ArtifactsPath>\n", StringComparison.Ordinal));
        tree.Build.Then(other, MsbuildStep.Restore, () => ElsewhereAt("a1"));
        tree.Build.Then(other, MsbuildStep.Properties, () => { });
        tree.Build.Then(other, MsbuildStep.Properties, () => ElsewhereAt("a2"));

        await tree.BindAsync();

        Assert.Equal(
            $"{CSharpResolver.AssetsElsewhere}: '{first}', then '{second}'",
            tree.Store.ReadGraphResolved<CSharpProjectRecord>(CSharpResolver.RecordFile(place, "Other/Other.csproj"), CSharpProjectRecord.What)!.Read.Why);
    }

    /// <summary>
    /// A project whose build names its assets file elsewhere than its readiness named once the bind asks it, another process's
    /// restore writing it there as that first ask answers: what that restore wrote is read and the project asked once more,
    /// whose answer names the same assets, so that answer is kept - two design-time asks, the project read - and a process
    /// begun again finds nothing moved. Red where the first answer is kept unasked again, or where the second ask's assets are
    /// weighed against what its readiness named rather than what the first ask named.
    /// </summary>
    [Fact]
    public async Task AProjectWhoseBuildNamesItsAssetsElsewhereOnce_IsAskedOnceMore_AndItsSecondAnswerKept()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var (place, other) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"));

        // Other comes to reference a package, so the sync restores it; another process then puts its assets elsewhere as the
        // restore ends, and restores it there as the bind's first ask of it answers.
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace Other;\npublic static class Made { }\n"));
        tree.Add(Project("Other", Other, packages: ["Shop.Generators"]));
        var text = File.ReadAllText(other);
        tree.Build.Then(other, MsbuildStep.Restore, () => File.WriteAllText(other, text.Replace("  <PropertyGroup>\n", "  <PropertyGroup>\n    <UseArtifactsOutput>true</UseArtifactsOutput>\n    <ArtifactsPath>$(MSBuildProjectDirectory)/../a1</ArtifactsPath>\n", StringComparison.Ordinal)));
        tree.Build.Then(other, MsbuildStep.CommandLine, () => MsbuildDouble.Restored(other));
        var before = tree.Build.Started.Count;

        await tree.BindAsync();

        Assert.Equal(2, tree.Build.Started.Skip(before).Count(request => MsbuildDouble.Given(request) is ["msbuild", var path, ..] && string.Equals(Path.GetFullPath(path), Path.GetFullPath(other), StringComparison.Ordinal) && request.Arguments.Contains("-t:Compile")));
        Assert.Null(tree.Store.ReadGraphResolved<CSharpProjectRecord>(CSharpResolver.RecordFile(place, "Other/Other.csproj"), CSharpProjectRecord.What)!.Read.Why);

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A project whose build names its assets file elsewhere than its readiness named once the bind asks it, another process's
    /// restore writing it there as that first ask answers and rewriting the assets once more as the second ask answers: what
    /// that restore wrote is read before the second ask, never after it, so the key of the answer kept stands for the restore
    /// that answer saw, and a process begun again finds the assets moved and asks the project again. Red where nothing is read
    /// before the second ask: the key would be read after it, standing for a restore its answer never saw, which no later sync
    /// would ask the project again for.
    /// </summary>
    [Fact]
    public async Task AProjectAskedOnceMoreForItsAssetsElsewhere_ARestoreLandingAsTheSecondAskAnswers_IsFoundMovedByTheNextSync()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var (place, other, assets) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"), temp.Combine("a1", "obj", "Other", "project.assets.json"));

        // Other comes to reference a package, so the sync restores it; another process then puts its assets elsewhere as the
        // restore ends, restores it there as the bind's first ask of it answers, and resolves the assets there anew as the
        // second answers.
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace Other;\npublic static class Made { }\n"));
        tree.Add(Project("Other", Other, packages: ["Shop.Generators"]));
        var text = File.ReadAllText(other);
        tree.Build.Then(other, MsbuildStep.Restore, () => File.WriteAllText(other, text.Replace("  <PropertyGroup>\n", "  <PropertyGroup>\n    <UseArtifactsOutput>true</UseArtifactsOutput>\n    <ArtifactsPath>$(MSBuildProjectDirectory)/../a1</ArtifactsPath>\n", StringComparison.Ordinal)));
        tree.Build.Then(other, MsbuildStep.CommandLine, () => MsbuildDouble.Restored(other));
        tree.Build.Then(other, MsbuildStep.CommandLine, () => File.WriteAllText(assets, "{\n  \"version\": 3,\n  \"resolved\": \"elsewhere\"\n}\n"));
        var before = tree.Build.Started.Count;

        await tree.BindAsync();

        // The premise: the project was asked twice, its second answer kept.
        Assert.Equal(2, tree.Build.Started.Skip(before).Count(request => MsbuildDouble.Given(request) is ["msbuild", var path, ..] && string.Equals(Path.GetFullPath(path), Path.GetFullPath(other), StringComparison.Ordinal) && request.Arguments.Contains("-t:Compile")));
        Assert.Null(tree.Store.ReadGraphResolved<CSharpProjectRecord>(CSharpResolver.RecordFile(place, "Other/Other.csproj"), CSharpProjectRecord.What)!.Read.Why);

        tree.Restart();

        Assert.True(await tree.MovedAsync());
    }

    /// <summary>
    /// What a restore wrote that a project's readiness weighs (<see cref="CSharpPreparation.IsCurrent"/>) - the props or the
    /// targets file for the build, the restore's cache or the dependency graph it restored from, or a package file the cache
    /// expects, as a packages folder cleared takes it - moving after this process's sync prepared the project and before its
    /// bind holds the place, the assets byte for byte as they were: what the project's readiness stands on is read from the
    /// one list of what the readiness weighs (<see cref="CSharpPreparation.StandingAsync"/>), so the answer the sync kept is not
    /// given back, the bind prepares the project again under its hold, and a process begun again finds nothing moved. Red where
    /// what the project's readiness stands on leaves out any of them.
    /// </summary>
    /// <param name="moved">What moves: <c>props</c>, <c>targets</c>, <c>cache</c>, <c>graph</c> or <c>package</c>.</param>
    [Theory]
    [InlineData("props")]
    [InlineData("targets")]
    [InlineData("cache")]
    [InlineData("graph")]
    [InlineData("package")]
    public async Task WhatARestoreWroteThatReadinessWeighs_MovingBetweenASyncsPreparationAndItsBindsHold_TheAssetsAsTheyWere_IsPreparedAgainUnderTheHold(string moved)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        await tree.BindAsync();
        var (place, other, obj) = (temp.Combine("resolved"), temp.Combine("Other", "Other.csproj"), temp.Combine("Other", "obj"));
        var (assets, package) = (Path.Combine(obj, "project.assets.json"), temp.Combine("packages", "system.commandline", "2.0.0", "system.commandline.2.0.0.nupkg.sha512"));
        var before = tree.Build.Started.Count;

        // This process's tree: Other references a package, so its sync restores it before its bind, the package laid out.
        tree.Build.ExpectedPackageFiles = [package];
        tree.Add(Project("Other", Other, packages: ["System.CommandLine"]));
        var waits = MachineWideHold.WaitBegins(OrchestrationStore.GraphResolvedLock(place));
        Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> binding;
        int started;

        using (await tree.StoreElsewhere().HoldGraphResolvedAsync(place, TestContext.Current.CancellationToken))
        {
            binding = tree.BindAsync();
            Assert.Same(waits, await Task.WhenAny(waits, binding));
            Assert.Equal([other], tree.Build.Started.Skip(before).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));
            var were = File.ReadAllBytes(assets);

            switch (moved)
            {
                case "props":
                    File.Delete(Path.Combine(obj, "Other.csproj" + CSharpSdkReads.PropsEnding));
                    break;
                case "targets":
                    File.Delete(Path.Combine(obj, "Other.csproj" + CSharpSdkReads.TargetsEnding));
                    break;
                case "cache":
                    var cache = Path.Combine(obj, CSharpPreparation.NoOpCache);
                    var said = JsonNode.Parse(File.ReadAllText(cache))!;
                    said["success"] = false;
                    File.WriteAllText(cache, said.ToJsonString());
                    break;
                case "graph":
                    // Another process's restore for its own project file, which references no package.
                    var graph = Path.Combine(obj, "Other.csproj" + CSharpPreparation.GraphEnding);
                    File.WriteAllText(graph, File.ReadAllText(graph).Replace("\"System.CommandLine\"", string.Empty, StringComparison.Ordinal));
                    break;
                default:
                    File.Delete(package);
                    break;
            }

            // The premise: the assets are as the sync's restore left them.
            Assert.Equal(were, File.ReadAllBytes(assets));
            started = tree.Build.Started.Count;
        }

        await binding;

        Assert.Equal([other], tree.Build.Started.Skip(started).Where(Restores).Select(request => MsbuildDouble.Given(request)[1]));

        tree.Restart();

        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A tree none of whose files the C# resolver binds - one that holds a project alone, which it judges, as one that holds no
    /// C# at all, which it is never asked of - keeps no index, for a link of it was made from nothing the resolver
    /// keeps: its whole judgement says nothing was kept of another tree, so a sync of it as it stood stands on its link. Red
    /// where a tree with no index of its own is judged moved though it holds no C# file.
    /// </summary>
    [Theory]
    [InlineData("App/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\" />\n")]
    [InlineData("notes.txt", "notes\n")]
    public async Task ATreeNoFileOfWhichTheResolverBinds_KeepsNothingOfAnotherTree_AndIsJudgedUnmoved(string path, string text)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, []);
        tree.Put(path, text);
        await tree.BindAsync();

        Assert.False(File.Exists(CSharpResolver.IndexFile(temp.Combine("resolved"))));
        Assert.False(await tree.MovedAsync());
    }

    /// <summary>
    /// A bind that stops once it began to keep its projects' records - before it wrote the tree's index standing for the tree
    /// - leaves the index standing for no tree (<see cref="CSharpTreeIndex.Tree"/>), so nothing it left is taken on by a
    /// change: the next sync by paths, of a tree whose entries read as the stopped one's did, binds every file as a whole sync
    /// binds it, saying why it judged the tree whole (<see cref="CSharpResolver.WholeOtherTree"/>).
    /// </summary>
    [Fact]
    public async Task ABindStoppedOnceItKeptRecords_LeavesAnIndexStandingForNoTree_AndTheNextSyncByPathsBindsAsAWholeSync()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        tree.Files.Unlistable.Add(temp.Combine("resolved", "projects"));

        var failed = await tree.BindAsync();

        Assert.All(failed.Values, file => Assert.StartsWith(CodeGraphResolvers.Failed, file.Tag, StringComparison.Ordinal));
        Assert.Null(tree.Index().Tree);

        tree.Files.Unlistable.Clear();
        tree.Edit("Other/Other.cs", Other + "// moved\n");
        var bound = await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));
        var whole = await tree.BindAsync();

        Assert.Equal([("judged", CSharpResolver.WholeOtherTree)], tree.Wholes);
        Assert.NotNull(tree.Index().Tree);
        Assert.Equal(["App/App.cs", "Lib/Lib.cs", "Other/Other.cs"], bound.Keys.Order(StringComparer.Ordinal));
        Assert.All(bound, file => Assert.Same(file.Value.Extract, whole[file.Key].Extract));
    }

    /// <summary>
    /// A bind by a change that stops once it kept a project's record wrote the tree's index standing for no tree before it
    /// kept any (<see cref="CSharpTreeIndex.Tree"/>), so nothing it left is taken on by a later change: the next sync by paths -
    /// in the same process, which holds nothing of the bind that stopped, and in one begun again - binds every file as a whole
    /// sync binds it, saying why it judged the tree whole (<see cref="CSharpResolver.WholeOtherTree"/>). Red where a bind by a
    /// change keeps a record while the index on disk stands for the tree its change is of.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ABindByAChangeStoppedOnceItKeptARecord_LeavesAnIndexStandingForNoTree_AndTheNextSyncByPathsBindsAsAWholeSync(bool restarted)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        var records = temp.Combine("resolved", "projects");
        var making = 0;
        tree.Files.StopsMaking = path => path == records && ++making == 2;
        tree.Edit("Lib/Lib.cs", Lib + "// moved\n");

        await Assert.ThrowsAsync<OperationCanceledException>(() => tree.BindAsync(new HashSet<string>(["Lib/Lib.cs"], StringComparer.Ordinal)));

        // The premise: it stopped as it was about to keep its second record, its first kept.
        Assert.Equal(2, making);
        Assert.Null(tree.Index().Tree);

        tree.Files.StopsMaking = null;

        if (restarted)
        {
            tree.Restart();
        }

        tree.Edit("Other/Other.cs", Other + "// moved\n");
        var bound = await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));
        var whole = await tree.BindAsync();

        Assert.Equal([("judged", CSharpResolver.WholeOtherTree)], tree.Wholes);
        Assert.NotNull(tree.Index().Tree);
        Assert.Equal(["Lib/Lib.cs", "Other/Other.cs"], bound.Keys.Order(StringComparer.Ordinal));
        Assert.All(bound, file => Assert.Same(file.Value.Extract, whole[file.Key].Extract));
    }

    /// <summary>
    /// A sync by paths in a process begun again that finds no index of the tree this build reads - taken out, or never written
    /// - judges the tree whole, binding every file as a whole sync binds it - answering its change's file, every other kept as
    /// the graph holds it, its tag what a whole sync gives it - and says why once
    /// (<see cref="CSharpResolver.WholeNoIndex"/>); one told no entries its change is of says that why
    /// (<see cref="CSharpResolver.WholeNoSince"/>). Red where either judges whole in silence, or says another's why.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsWithNoIndexOrNoEntriesItsChangeIsOf_IsJudgedWhole_SayingWhy()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        tree.Restart();
        File.Delete(CSharpResolver.IndexFile(temp.Combine("resolved")));
        File.Delete(CSharpResolver.IndexJournal(temp.Combine("resolved")));
        tree.Edit("Other/Other.cs", Other + "// moved\n");

        var bound = await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));

        Assert.Equal([("judged", CSharpResolver.WholeNoIndex)], tree.Wholes);
        Assert.Equal(["Other/Other.cs"], bound.Keys);

        tree.Wholes.Clear();
        tree.Edit("Other/Other.cs", Other + "// moved again\n");

        _ = await tree.MovedUnsincedAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));

        Assert.Equal([("judged", CSharpResolver.WholeNoSince)], tree.Wholes);
    }

    /// <summary>
    /// The tree's index holds, of each project, what the bind left of it and what its record says of its units, always
    /// (<see cref="CSharpIndexedProject.Bind"/>, <see cref="CSharpIndexedProject.Units"/>): an index on disk a project of
    /// which misses either does not read - told, taken as none - so a sync by paths in a process begun again judges the tree
    /// whole, saying why once (<see cref="CSharpResolver.WholeNoIndex"/>) and telling the index once - the judgement reads it
    /// once, for its change and for what it kept alike - and binds every file as a whole sync binds it: its change's file
    /// answered, every other kept as the graph holds it, a whole sync after it keeping each as it stands. Red where such an index
    /// is read, its project taken on with what the bind left of it, or its units, missing, or where it is told twice.
    /// </summary>
    [Theory]
    [InlineData(nameof(CSharpIndexedProject.Units))]
    [InlineData(nameof(CSharpIndexedProject.Bind))]
    public async Task AnIndexAProjectOfWhichMissesWhatTheBindLeft_DoesNotRead_AndASyncByPathsBindsAsAWholeSync_SayingWhy(string member)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        tree.Restart();
        var indexFile = CSharpResolver.IndexFile(temp.Combine("resolved"));
        var index = JsonNode.Parse(File.ReadAllText(indexFile))!.AsObject();
        var projects = index[JsonStateFile.MemberName(nameof(CSharpTreeIndex.Projects))]!.AsArray();

        // The premise: the bind wrote the member for each project, and it is taken out of the first alone.
        Assert.Equal(3, projects.Count);
        Assert.All(projects, project => Assert.NotNull(project![JsonStateFile.MemberName(member)]));
        Assert.True(projects[0]!.AsObject().Remove(JsonStateFile.MemberName(member)));

        File.WriteAllText(indexFile, index.ToJsonString() + "\n");
        tree.Edit("Other/Other.cs", Other + "// moved\n");

        var bound = await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));
        string[] files = ["App/App.cs", "Lib/Lib.cs", "Other/Other.cs"];
        var held = files.ToDictionary(file => file, tree.HeldOf, StringComparer.Ordinal);
        var whole = await tree.BindAsync();

        Assert.Equal([("judged", CSharpResolver.WholeNoIndex)], tree.Wholes);
        Assert.Equal(2, tree.Said.Split($"'{indexFile}' is {CSharpTreeIndex.What}, and does not read as one: ", StringSplitOptions.None).Length);
        Assert.Equal(["Other/Other.cs"], bound.Keys);
        Assert.Equal(files, whole.Keys.Order(StringComparer.Ordinal));
        Assert.All(files, file => Assert.Same(held[file], whole[file].Extract));
    }

    /// <summary>
    /// A tree moved elsewhere whole - its entries reading as they did, what the resolver keeps of it where it was - is bound by
    /// the next sync by paths of a process begun again as a whole sync binds it: the tree's index places each project at the
    /// root it was bound at, so nothing of it is taken on (<see cref="CSharpResolver.WholeOtherProjects"/>, said once) - its
    /// change's file answered, and every other kept as the graph holds it, for a project's key is the same wherever its tree
    /// stands; a whole sync after it keeps each as it stands. Red where the index's projects are taken on wherever the root
    /// now puts them, and where a key names a path by where the tree stands.
    /// </summary>
    [Fact]
    public async Task ATreeMovedElsewhere_IsBoundByTheNextSyncByPathsAsAWholeSyncBindsIt_SayingWhy()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)], root: "repo");
        await tree.BindAsync();
        tree.Restart();
        tree.MoveTo("moved");
        tree.Edit("Other/Other.cs", Other + "// moved\n");

        var bound = await tree.BindAsync(new HashSet<string>(["Other/Other.cs"], StringComparer.Ordinal));
        string[] files = ["App/App.cs", "Lib/Lib.cs", "Other/Other.cs"];
        var held = files.ToDictionary(file => file, tree.HeldOf, StringComparer.Ordinal);
        var whole = await tree.BindAsync();

        Assert.Equal([("judged", CSharpResolver.WholeOtherProjects)], tree.Wholes);
        Assert.Equal(["Other/Other.cs"], bound.Keys);
        Assert.Equal(files, whole.Keys.Order(StringComparer.Ordinal));
        Assert.All(files, file => Assert.Same(held[file], whole[file].Extract));
    }

    /// <summary>
    /// The projects a project's key holds stand in it by the names the key gives them, never by their full paths: of a project
    /// that references one in the tree and one outside it, a tree moved to where its own projects stand after the other gives
    /// the project the key it had. Red where a key puts the projects a build references in the order of their full paths.
    /// </summary>
    [Fact]
    public async Task AProjectReferencingOneInTheTreeAndOneOutsideIt_HasOneKey_WhereverItsTreeStands()
    {
        using var temp = new TempDirectory();
        Directory.CreateDirectory(temp.Combine("m", "Ext"));
        File.WriteAllText(temp.Combine("m", "Ext", "Ext.csproj"), new MsbuildProject { BuildWrites = false }.Text);
        File.WriteAllText(temp.Combine("m", "Ext", "Ext.cs"), "namespace Ext;\npublic static class Away { }\n");
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])], root: "a");
        tree.Put("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj", "../../m/Ext/Ext.csproj"] }.Text);
        var before = await tree.BindAsync();
        tree.Restart();
        tree.MoveTo("z");
        var after = await tree.BindAsync();

        // The premise: the one outside stands after the tree's own where the tree was, and before it where it is.
        Assert.True(string.CompareOrdinal(temp.Combine("a"), temp.Combine("m")) < 0 && string.CompareOrdinal(temp.Combine("m"), temp.Combine("z")) < 0);
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], Targets(after["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Equal(before["App/App.cs"].Tag, after["App/App.cs"].Tag);
    }

    /// <summary>
    /// A bind by a change that keys a project again without reading it again - one whose key holds a project the change reached
    /// - puts what it left of that project in the tree's index (<see cref="CSharpIndexedBind"/>) as a whole sync leaves it, so
    /// a process begun again takes on what the last bind left, never what the one before it left. Its premises checked within:
    /// the change asks Lib alone again, which its build compiles with another symbol now, and App's key - which holds Lib's - moves with it. Red where the index keeps the bind an
    /// earlier sync left of a project not read again.
    /// </summary>
    [Fact]
    public async Task AProjectKeyedAgainButNotReadAgain_IsInTheIndexAsTheBindLeftIt()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        var first = BindOf(tree, "App/App.csproj");
        tree.Build.Amends(temp.Combine("Lib", "Lib.csproj"), arguments => arguments.Append("/define:ADDED"));
        tree.Edit("Lib/Added.cs", "namespace Lib;\npublic static class Added { public static int Go() => 1; }\n");
        var asked = tree.Build.Started.Count;

        _ = await tree.BindAsync(new HashSet<string>(["Lib/Added.cs"], StringComparer.Ordinal));
        var byChange = BindOf(tree, "App/App.csproj");

        // The premises: App is not read again, and is keyed again - its key moved with Lib's.
        Assert.Equal([temp.Combine("Lib", "Lib.csproj")], Asked(tree, asked));
        Assert.NotEqual(first.Key, byChange.Key);

        _ = await tree.BindAsync();

        Assert.Equal(Written(BindOf(tree, "App/App.csproj")), Written(byChange));

        // What the tree's index holds of the bind of project.
        static CSharpIndexedBind BindOf(Tree tree, string project) => tree.Index().Projects.Single(entry => entry.Project == project).Bind;

        // The bind as the index writes it.
        static string Written(CSharpIndexedBind bind) => System.Text.Json.JsonSerializer.Serialize(bind);
    }

    /// <summary>
    /// A C# file coming below no project's folder that a project's glob compiles - a glob that met no file before - is what
    /// every project may read: a sync by paths adding it binds it as a whole sync binds it, compiled by the project whose glob
    /// meets it - in the process that bound the tree, and in one begun again, which judges the change by the tree's index.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACFileComingBelowNoProjectsFolder_ThatAGlobCompiles_IsBoundByASyncByPaths_AsAWholeSyncBindsIt(bool restarted)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", "namespace App;\npublic static class Use { public static int Go() => 1; }\n", shared: ["contracts/*.cs"]), Project("Other", Other)]);
        await tree.BindAsync();

        if (restarted)
        {
            tree.Restart();
        }

        tree.Edit("contracts/Order.cs", "namespace App;\npublic static class Order { public static int Go() => Use.Go(); }\n");
        var bound = await tree.BindAsync(new HashSet<string>(["contracts/Order.cs"], StringComparer.Ordinal));
        var whole = await tree.BindAsync();

        Assert.Contains("contracts/Order.cs", bound.Keys);
        Assert.Equal(["csharp:/App/App.Use.Go()"], Targets(bound["contracts/Order.cs"].Extract, "csharp:/App/App.Order.Go()", "Go"));
        Assert.All(bound, file => Assert.Same(file.Value.Extract, whole[file.Key].Extract));
    }

    /// <summary>
    /// A C# file a project compiles from beside its folder, which its build names through the folder above, given another name leaves the key of the project what it was, as one below its folder does: which files a
    /// build compiles is each file's own to say. So its own file, and that of a project that references it, are bound to nothing anew. Its generators, which may read a path, run again all the same: what
    /// they write is the key's.
    /// </summary>
    [Fact]
    public async Task ACFileCompiledFromBesideTheProject_GivenAnotherName_LeavesTheProjectsKeyWhatItWas()
    {
        using var temp = new TempDirectory();
        const string Order = "namespace Lib;\npublic static class Order { public static int Go() => 1; }\n";
        using var tree = new Tree(temp, [Project("Lib", Lib, shared: ["contracts/*.cs"], packages: ["Shop.Generators"]), Project("App", App, references: ["Lib"])]);
        tree.Build.Generator("Shop.Generators", ("Made.g.cs", "namespace Lib;\npublic static class Made { }\n"));
        tree.Edit("contracts/Order.cs", Order);

        // As the build tool writes a glob's files: by the glob's own way to them.
        tree.Build.Amends(temp.Combine("Lib", "Lib.csproj"), arguments => arguments.SelectMany(argument => argument != "../contracts/*.cs" ? [argument]
            : Directory.EnumerateFiles(temp.Combine("contracts")).Select(file => Path.Combine(temp.Combine("Lib"), "..", "contracts", Path.GetFileName(file)))));
        await tree.BindAsync();
        var before = Keys();

        tree.Remove("contracts/Order.cs");
        tree.Edit("contracts/Placed.cs", Order);
        var asked = tree.Build.Started.Count;
        var bound = await tree.BindAsync();

        Assert.Equal(["csharp:/Lib/Lib.Order", "csharp:/Lib/Lib.Order.Go()"], bound["contracts/Placed.cs"].Extract.Nodes.Select(node => node.Id.Whole()).Where(id => id.StartsWith("csharp:/Lib/Lib.Order", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(before, Keys());
        Assert.Equal([temp.Combine("Lib")], tree.Build.Started.Skip(asked).Where(request => MsbuildDouble.Verb(request) == "exec").Select(request => request.WorkingDirectory));

        string Keys() => string.Join('\n', tree.Index().Projects.OrderBy(entry => entry.Project, StringComparer.Ordinal).Select(entry => $"{entry.Project} {entry.Bind.Key}"));
    }

    /// <summary>
    /// A file below a project's folder renamed by its case alone, its text as it was - a C# source, or a file of another
    /// kind - on a tree whose file system finds a name in any case - the system's own, or one that compares paths the other
    /// way round (<see cref="ReadKeeping.FlipsCase"/>) - is bound by a sync by paths as a whole sync binds it, whichever order
    /// its change names the two spellings in: the listing holds the file the change names gone in the other spelling as the
    /// very one, with the very blob, so the tree is judged whole (<see cref="CSharpResolver.WholeEveryProject"/>), never left
    /// holding the file with neither spelling's blob. Where the file system tells the cases apart, the two are two files, and
    /// nothing is judged whole. Red where a path held with its blob is passed over however the listing spells it.
    /// </summary>
    [Theory]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, true)]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    public async Task AFileRenamedByItsCaseAlone_IsBoundByASyncByPaths_AsAWholeSyncBindsIt_InEitherOrder(bool flipsCase, bool comingFirst, bool source)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        tree.Files.FlipsCase = flipsCase;
        var folded = PathCase.In(tree.Files, temp.Path).Equals("a", "A");
        var (going, coming) = source ? ("Lib/Lib.cs", "Lib/lib.cs") : ("Lib/settings.json", "Lib/Settings.json");

        if (!source)
        {
            tree.Put(going, "{}\n");
        }

        await tree.BindAsync();

        tree.Remove(going);

        if (source)
        {
            tree.Edit(coming, Lib);
        }
        else
        {
            tree.Put(coming, "{}\n");
        }

        var bound = await tree.BindAsync(new HashSet<string>(comingFirst ? [coming, going] : [going, coming], StringComparer.Ordinal));
        var wholes = tree.Wholes.ToList();
        var whole = await tree.BindAsync();

        List<(string What, string Why)> judged = folded ? [("judged", CSharpResolver.WholeEveryProject)] : [];
        Assert.Equal(judged, wholes);
        Assert.All(bound, file => Assert.Same(file.Value.Extract, whole[file.Key].Extract));

        if (source)
        {
            Assert.Contains(coming, bound.Keys);
            Assert.DoesNotContain(bound[coming].Extract.Dynamic, mark => CodeGraphResolverMarks.IsOne(mark.Kind));
        }
    }

    /// <summary>
    /// A sync by paths whose change touches what every project may read - a props or targets file, a build file found by its
    /// name, a project file, a global.json, the build tool's response file, a C# file coming or going below no project's
    /// folder - is judged whole, in the process that bound the tree and in one begun again: it asks again each project a
    /// whole sync of the tree asks again, never only those whose own reads the change names - what the listing gives every
    /// project's record is read of no project's own reads - and says why it judged the tree whole
    /// (<see cref="CSharpResolver.WholeEveryProject"/>), once. Red where such a change is judged by what it reaches - a
    /// global.json or a response file every project's record names reaches every project alike - or whole in silence.
    /// </summary>
    [Theory]
    [InlineData("props", false)]
    [InlineData("props", true)]
    [InlineData("found", false)]
    [InlineData("found", true)]
    [InlineData("project", false)]
    [InlineData("project", true)]
    [InlineData("global", false)]
    [InlineData("global", true)]
    [InlineData("response", false)]
    [InlineData("response", true)]
    [InlineData("coming", false)]
    [InlineData("coming", true)]
    [InlineData("going", false)]
    [InlineData("going", true)]
    public async Task ASyncByPathsTouchingWhatEveryProjectMayRead_AsksWhatAWholeSyncAsks(string touched, bool restarted)
    {
        var whole = await AskedAfterAsync(touched, restarted, byPaths: false);
        var byPaths = await AskedAfterAsync(touched, restarted, byPaths: true);

        Assert.NotEmpty(whole.Asked);
        Assert.Equal(whole.Asked, byPaths.Asked);
        Assert.Empty(whole.Wholes);
        Assert.Equal([("judged", CSharpResolver.WholeEveryProject)], byPaths.Wholes);
    }

    /// <summary>
    /// The projects a sync asks again, by their paths from the root, in order: of a tree of three projects and a C# file below
    /// none, bound once - its resolver begun again where <paramref name="restarted"/> - after the change
    /// <paramref name="touched"/> names, told its paths where <paramref name="byPaths"/>, else whole.
    /// </summary>
    private static async Task<(IReadOnlyList<string> Asked, IReadOnlyList<(string What, string Why)> Wholes)> AskedAfterAsync(string touched, bool restarted, bool byPaths)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        tree.Edit("loose/Gone.cs", "namespace Loose;\npublic static class Gone { }\n");
        await tree.BindAsync();

        if (restarted)
        {
            tree.Restart();
        }

        var changed = touched switch
        {
            "props" => Put("build/Common.props", "<Project />\n"),
            "found" => Put("nuget.config", "<configuration />\n"),
            "project" => Put("New/New.csproj", new MsbuildProject { BuildWrites = false }.Text),
            "global" => Put("global.json", "{}\n"),
            "response" => Put(MsbuildExtractor.ResponseFile, "-property:Configuration=Release\n"),
            "coming" => Edited("loose/Order.cs", "namespace Loose;\npublic static class Order { }\n"),
            _ => Removed("loose/Gone.cs"),
        };

        var asked = tree.Build.Started.Count;
        _ = byPaths ? await tree.BindAsync(new HashSet<string>([changed], StringComparer.Ordinal)) : await tree.BindAsync();
        return ([.. Asked(tree, asked).Select(project => Path.GetRelativePath(temp.Path, project).Replace('\\', '/'))], [.. tree.Wholes]);

        string Put(string path, string text)
        {
            tree.Put(path, text);
            return path;
        }

        string Edited(string path, string text)
        {
            tree.Edit(path, text);
            return path;
        }

        string Removed(string path)
        {
            tree.Remove(path);
            return path;
        }
    }

    /// <summary>
    /// A build file a build finds by its name - a NuGet configuration, an analyzer configuration - at the tree's root, above
    /// every project, spelled in another case than its tools spell it, is found as the tree's file system finds a name: where
    /// it finds one in any case - the system's own, or one that compares paths the other way round
    /// (<see cref="ReadKeeping.FlipsCase"/>) - it keys each project below it, so a sync by paths editing it is judged whole
    /// (<see cref="CSharpResolver.WholeEveryProject"/>) and asks each again; where it tells the cases apart it is no file a
    /// build finds by its name, keys no project, and its edit asks nothing again. Red where the names are matched by their
    /// case alone, whatever the file system.
    /// </summary>
    [Theory]
    [InlineData("NUGET.CONFIG", false)]
    [InlineData("NUGET.CONFIG", true)]
    [InlineData(".EditorConfig", false)]
    [InlineData(".EditorConfig", true)]
    public async Task ABuildFileFoundByItsName_SpelledInAnotherCase_IsFoundAsTheTreesFileSystemFindsAName(string path, bool folds)
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        tree.Files.FlipsCase = PathCase.In(tree.Files, temp.Path).Equals("a", "A") != folds;
        var nuget = path.EndsWith(".CONFIG", StringComparison.Ordinal);
        tree.Put(path, nuget ? "<configuration />\n" : "root = true\n");
        await tree.BindAsync();
        var asked = tree.Build.Started.Count;

        // The premise: the tree's file system finds a name in any case where the row says it does, and not otherwise.
        Assert.Equal(folds, PathCase.In(tree.Files, temp.Path).Equals("a", "A"));

        tree.Put(path, nuget ? "<configuration>\n</configuration>\n" : "root = false\n");
        await tree.BindAsync(new HashSet<string>([path], StringComparer.Ordinal));
        string[] reached = [temp.Combine("App", "App.csproj"), temp.Combine("Lib", "Lib.csproj")];
        (string What, string Why)[] wholes = folds ? [("judged", CSharpResolver.WholeEveryProject)] : [];

        Assert.Equal(wholes, tree.Wholes);
        Assert.Equal(folds ? reached : [], Asked(tree, asked));
    }

    /// <summary>
    /// The units a compare tells each file of are read from the tree's index (<see cref="CSharpIndexedUnits"/>), never from a
    /// project's record: with every record taken out, a file the last bind saw and one added beside it are told the units
    /// and what they see they were told before - in the process that bound the tree, and in one begun again, which reads
    /// the index once.
    /// </summary>
    [Fact]
    public async Task TheUnitsACompareTells_AreReadFromTheTreesIndex_NeverFromARecord()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"])]);
        await tree.BindAsync();
        var units = await tree.UnitsOfAsync("App/Added.cs");
        var told = Said(units);

        Assert.Equal([$"{CSharpIds.Unit("App", null)} sees {CSharpIds.Unit("App", null)} {CSharpIds.Unit("Lib", null)}", $"{CSharpIds.Unit("App", null)} sees {CSharpIds.Unit("App", null)} {CSharpIds.Unit("Lib", null)}", $"{CSharpIds.Unit("Lib", null)} sees {CSharpIds.Unit("Lib", null)}"], told);

        tree.ForgetRecords();

        Assert.Equal(told, Said(await tree.UnitsOfAsync("App/Added.cs")));

        tree.Restart();

        Assert.Equal(told, Said(await tree.UnitsOfAsync("App/Added.cs")));

        static string[] Said(Func<string, CodeGraphUnits> units)
            => [.. new[] { "App/App.cs", "App/Added.cs", "Lib/Lib.cs" }.Select(units).Select(each => each.Untold ?? $"{string.Join(' ', each.Names)} sees {(each.Sees is { } sees ? string.Join(' ', sees) : "untold")}")];
    }

    /// <summary>
    /// The units of a compare, read from the tree's index (<see cref="CSharpIndexedUnits"/>), in trees of 3, 6 and 9
    /// projects - in the process that bound the tree and in one begun again - take as many steps more from 3 projects to 6
    /// as from 6 to 9: what each project adds alike, its record never read.
    /// </summary>
    [Fact]
    public async Task TheUnitsOfACompare_TakeAsManyStepsMoreForEachProject_FromTheIndex()
    {
        var held = new List<long>();
        var begun = new List<long>();

        foreach (var size in new[] { 3, 6, 9 })
        {
            using var temp = new TempDirectory();
            var names = Enumerable.Range(0, size).Select(at => $"p{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}").ToList();
            using var tree = new Tree(temp, [.. names.Select(name => Project(name, Chained(name)))]);
            await tree.BindAsync();
            tree.ForgetRecords();
            var added = $"{names[0]}/Added.cs";

            held.Add(await Work.CountedAsync(async () => Assert.Equal([CSharpIds.Unit(names[0], null)], (await tree.UnitsOfAsync(added))(added).Names)));
            tree.Restart();
            begun.Add(await Work.CountedAsync(async () => Assert.Equal([CSharpIds.Unit(names[0], null)], (await tree.UnitsOfAsync(added))(added).Names)));
        }

        Assert.Equal(held[1] - held[0], held[2] - held[1]);
        Assert.Equal(begun[1] - begun[0], begun[2] - begun[1]);
        Assert.True(held[1] > held[0]);
    }

    /// <summary>
    /// An assembly outside the tree two projects of three read, rewritten in place - no file of the tree moved, its size and
    /// write time kept, its module version id alone new - is told by the stamp each sync reads of it (<see cref="CSharpTreeIndex"/>),
    /// whatever the change of a sync by paths names: those two projects alone are asked of their build tool again and their
    /// files bound against it as it stands now, the third's not.
    /// </summary>
    [Fact]
    public async Task AnAssemblyOutsideTheTreeRewrittenInPlace_IsBoundAgainByASyncByPaths_InExactlyTheProjectsThatReadIt()
    {
        using var temp = new TempDirectory();
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", Held));
        using var tree = new Tree(temp, [Project("App", Called, assemblies: [api]), Project("Bpp", Called.Replace("App", "Bpp", StringComparison.Ordinal), assemblies: [api]), Project("Other", Other)]);
        tree.Put("notes.txt", "one\n");
        await tree.BindAsync();
        tree.Put("notes.txt", "two\n");
        await tree.BindAsync(new HashSet<string>(["notes.txt"], StringComparer.Ordinal));
        var asked = tree.Build.Started.Count;

        var stood = File.GetLastWriteTimeUtc(api);
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", Making));
        File.SetLastWriteTimeUtc(api, stood);
        tree.Put("notes.txt", "three\n");
        var again = await tree.BindAsync(new HashSet<string>(["notes.txt"], StringComparer.Ordinal));

        Assert.Equal([temp.Combine("App", "App.csproj"), temp.Combine("Bpp", "Bpp.csproj")], Asked(tree, asked));
        Assert.Equal(["App/App.cs", "Bpp/Bpp.cs"], again.Keys.Order(StringComparer.Ordinal));
        Assert.Equal([CodeGraphOutside.Of("Api", "M:Api.Thing.Make")], Targets(again["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
        Assert.Equal([CodeGraphOutside.Of("Api", "M:Api.Thing.Make")], Targets(again["Bpp/Bpp.cs"].Extract, "csharp:/Bpp/Bpp.Use.Go()", "Make"));
    }

    /// <summary>
    /// A file of a project's folder that is no C# file, which a step of its build may read, edited and told by a sync by paths,
    /// reaches that project by the folder its inputs listed (<see cref="CSharpTreeIndex"/>): it alone is asked of its build
    /// tool again.
    /// </summary>
    [Fact]
    public async Task AFileOfAProjectsFolderEditedBySyncByPaths_AsksThatProjectAloneAgain()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("App", Plain), Project("Other", Other)]);
        tree.Put("App/notes.txt", "one\n");
        await tree.BindAsync();
        tree.Put("App/notes.txt", "two\n");
        await tree.BindAsync(new HashSet<string>(["App/notes.txt"], StringComparer.Ordinal));
        var asked = tree.Build.Started.Count;

        tree.Put("App/notes.txt", "three\n");
        await tree.BindAsync(new HashSet<string>(["App/notes.txt"], StringComparer.Ordinal));

        Assert.Equal([temp.Combine("App", "App.csproj")], Asked(tree, asked));
    }

    /// <summary>
    /// A library's source edited and told by a sync by paths binds again its file alone where nothing it shows another file moved - a comment -, and with it each file
    /// of a project referencing it that is bound to what did - a method that takes another thing -, no other project's: what the compiler binds of the rest reads neither.
    /// </summary>
    [Fact]
    public async Task ASyncByPathsOfALibrarysSource_BindsAgainTheProjectsReferencingIt_AndNoOther()
    {
        using var temp = new TempDirectory();
        using var tree = new Tree(temp, [Project("Lib", Lib), Project("App", App, references: ["Lib"]), Project("Other", Other)]);
        await tree.BindAsync();
        tree.Edit("Lib/Lib.cs", Lib + "// one\n");
        await tree.BindAsync(new HashSet<string>(["Lib/Lib.cs"], StringComparer.Ordinal));

        tree.Edit("Lib/Lib.cs", Lib + "// two\n");
        var again = await tree.BindAsync(new HashSet<string>(["Lib/Lib.cs"], StringComparer.Ordinal));

        Assert.Equal(["Lib/Lib.cs"], again.Keys);

        tree.Edit("Lib/Lib.cs", Lib.Replace("Make()", "Make(int one = 1)", StringComparison.Ordinal));
        var shown = await tree.BindAsync(new HashSet<string>(["Lib/Lib.cs"], StringComparer.Ordinal));

        Assert.Equal(["App/App.cs", "Lib/Lib.cs"], shown.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make(int)"], Targets(shown["App/App.cs"].Extract, "csharp:/App/App.Use.Go()", "Make"));
    }

    /// <summary>
    /// A project whose build reads a file in each of as many folders outside its own, and whose builds' outputs the tree
    /// lists, is judged again in work linear in them: each file it reads and each folder it is watched by gone through once,
    /// the files its builds write passed over.
    /// </summary>
    [Fact]
    public async Task AProjectReadingFilesOfManyFolders_ItsOutputsListed_IsJudgedInWorkLinearInThem()
    {
        var measured = new Dictionary<int, long>();

        foreach (var size in new[] { 10, 20, 30 })
        {
            using var temp = new TempDirectory();
            var names = Enumerable.Range(0, size).Select(at => $"f{at.ToString("D3", System.Globalization.CultureInfo.InvariantCulture)}").ToList();
            using var tree = new Tree(temp, [Project("App", Plain) with { Embedded = [.. names.Select(name => $"Shared/{name}/logo.txt")] }]);

            foreach (var name in names)
            {
                tree.Put($"Shared/{name}/logo.txt", "one\n");
                tree.Put($"App/bin/Debug/net10.0/{name}.dll", "built\n");
            }

            await tree.BindAsync();
            tree.Put($"Shared/{names[^1]}/logo.txt", "two\n");
            measured[size] = await Work.CountedAsync(() => tree.BindAsync());
        }

        LinearWork.Grows(size => measured[size], 10, "judging what a project's build reads, its outputs listed");
    }
}
