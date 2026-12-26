using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;

namespace DssHarness.Tests;

/// <summary>
/// A sync binds a tree again where what its resolvers read for it moved, through the service as an agent's tools sync it, on
/// the build tool's double: a project file of the tree that moved; a restore run outside the graph and an assembly outside
/// the tree a project is given, each rewriting its file in place keeping its size and write time, no file of the tree moved -
/// each binds its project again, and a sync after it, nothing moved, asks the build tool nothing; so does a file an item type
/// the repository's targets file declares names, outside the project's folder or outside the tree, and one coming into a
/// folder its glob takes files of, but a project an item names, watched as the project it is. Generated code the graph
/// keeps out is never asked of a resolver. A view dropped takes with it what its resolvers kept of its worktree's projects,
/// and leaves the base's.
/// </summary>
public sealed class CodebaseGraphResolvedInputsTests
{
    private const string Lib = "namespace Lib;\npublic static class Thing { public static int Make() => 1; }\n";

    private const string UseLib = "namespace App;\npublic static class Use { public static int Go() => Lib.Thing.Make(); }\n";

    private const string UseApi = "namespace App;\npublic static class Use { public static int Go() => Api.Thing.Make(); }\n";

    private const string Go = "csharp:/App/App.Use.Go()";

    /// <summary>
    /// A project file that moved - a reference to another project of the tree written in it - binds its project again as its
    /// build now compiles it: the call into the project it now references, in error before, bound to the member it calls.
    /// </summary>
    [Fact]
    public async Task AProjectFileThatMoved_BindsItsProjectAgain_AsItsBuildNowCompilesIt()
    {
        using var tree = await TreeAsync(new MsbuildProject { BuildWrites = false }, UseLib);
        var first = await ExtractAsync(tree, "App/Use.cs");

        Assert.Equal([CodeGraphResolverMarks.InError], first.Dynamic.Select(mark => mark.Kind));
        Assert.Equal([], CSharpTrees.Targets(first, Go, "Make"));

        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] });
        await tree.CommitAsync();
        await tree.SyncAsync();
        var again = await ExtractAsync(tree, "App/Use.cs");

        Assert.Empty(again.Dynamic);
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], CSharpTrees.Targets(again, Go, "Make"));
    }

    /// <summary>
    /// A restore run outside the graph - a project's assets file written anew keeping its size and write time, its content
    /// alone new, no file of the tree moved, so the tree reads as it did - is what the resolver read moving: the sync links
    /// again, that project alone asked of its build tool again - its properties, its compiler command line -, its generators
    /// not run again, nothing they read having moved. Its build tool alone reads the assets, so where its answer holds
    /// nothing is bound again: each file keeps its tag; and a sync after it, nothing moved, asks the build tool nothing,
    /// links nothing and keeps every tag.
    /// </summary>
    [Fact]
    public async Task ARestoreRunOutsideTheGraph_AsksItsProjectAgain_AndBindsNothingAgainWhereItsAnswerHolds()
    {
        using var tree = await TreeAsync(new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }, UseLib);
        var before = tree.Manifest();
        var asked = tree.Msbuild.Started.Count;

        var assets = Path.Combine(tree.Tree, "App", "obj", "project.assets.json");
        var stood = (new FileInfo(assets).Length, File.GetLastWriteTimeUtc(assets));
        File.WriteAllText(assets, File.ReadAllText(assets).Replace("\"version\": 3", "\"version\": 4", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(assets, stood.Item2);

        // Only its content tells the restore moved: its size and its write time are what they were.
        Assert.Equal(stood, (new FileInfo(assets).Length, File.GetLastWriteTimeUtc(assets)));

        var moved = await tree.SyncAsync();
        var after = tree.Manifest();
        var app = Path.Combine(tree.Tree, "App", "App.csproj");

        Assert.Equal([("msbuild", app), ("msbuild", app)], tree.Msbuild.Started.Skip(asked).Select(request => (MsbuildDouble.Verb(request), MsbuildDouble.Given(request)[1])));
        Assert.NotNull(moved.Resolved);
        Assert.Equal(before.Files["App/Use.cs"].Settings, after.Files["App/Use.cs"].Settings);
        Assert.Equal(before.Files["Lib/Thing.cs"].Settings, after.Files["Lib/Thing.cs"].Settings);
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], CSharpTrees.Targets(await ExtractAsync(tree, "App/Use.cs"), Go, "Make"));

        var settled = tree.Msbuild.Started.Count;
        var kept = await tree.SyncAsync();

        Assert.Equal(settled, tree.Msbuild.Started.Count);
        Assert.Null(kept.Resolved);
        Assert.Equal(after.Files.Select(file => (file.Key, file.Value.Settings)), tree.Manifest().Files.Select(file => (file.Key, file.Value.Settings)));
    }

    /// <summary>
    /// An assembly outside the tree a project is given by its path, rewritten in place - no file of the tree moved, and the
    /// assembly's size and write time kept, its module version id alone new - is what the resolver read moving: the sync
    /// binds the project again against the assembly as it stands now, the call it gave no member of - in error, a doubt -
    /// bound to the member it holds since, outside the repository.
    /// </summary>
    [Fact]
    public async Task AnAssemblyOutsideTheTreeRewrittenInPlace_BindsItsProjectAgainstIt()
    {
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", "namespace Api { public static class Thing { public static int Hold() => 1; } }\n"));
        using var tree = await TreeAsync(new MsbuildProject { BuildWrites = false, Assemblies = [api] }, UseApi);
        var first = await ExtractAsync(tree, "App/Use.cs");

        Assert.Equal([CodeGraphResolverMarks.InError], first.Dynamic.Select(mark => mark.Kind));
        Assert.Equal([], CSharpTrees.Targets(first, Go, "Make"));

        var stood = (new FileInfo(api).Length, File.GetLastWriteTimeUtc(api));
        File.WriteAllBytes(api, MsbuildDouble.Emit("Api", "namespace Api { public static class Thing { public static int Make() => 1; } }\n"));
        File.SetLastWriteTimeUtc(api, stood.Item2);

        // Only its id tells the assembly moved: its size and its write time are what they were.
        Assert.Equal(stood, (new FileInfo(api).Length, File.GetLastWriteTimeUtc(api)));

        await tree.SyncAsync();
        var again = await ExtractAsync(tree, "App/Use.cs");

        Assert.Empty(again.Dynamic);
        Assert.Equal([CodeGraphOutside.Of("Api", "M:Api.Thing.Make")], CSharpTrees.Targets(again, Go, "Make"));
    }

    /// <summary>
    /// A reference that names by its path alone a file a build of the tree writes - a <c>Reference</c>'s <c>HintPath</c> to the
    /// other project's assembly, old bytes of it there - is the compilation of the build that writes it, never that file read
    /// as code outside: the call binds to the member the project's source declares, which the old file does not hold; a sync
    /// after it, nothing moved, asks the build tool nothing, nor one after the file is written again; and a change of that
    /// project's source binds the file again.
    /// </summary>
    [Fact]
    public async Task AReferenceByPathToAFileABuildOfTheTreeWrites_IsThatBuildsCompilation_NeverTheOldFile()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false });
        tree.Write("Lib/Thing.cs", Lib);
        var built = Path.Combine(tree.Tree, "Lib", "bin", "Debug", "net10.0", "Lib.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(built)!);
        File.WriteAllBytes(built, MsbuildDouble.Emit("Lib", "namespace Lib { public static class Thing { public static int Old() => 1; } }\n"));
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Assemblies = [built] });
        tree.Write("App/Use.cs", UseLib);
        await tree.CommitAsync();
        await tree.SyncAsync();
        var first = await ExtractAsync(tree, "App/Use.cs");

        Assert.Empty(first.Dynamic);
        Assert.Equal(["csharp:/Lib/Lib.Thing.Make()"], CSharpTrees.Targets(first, Go, "Make"));

        var asked = tree.Msbuild.Started.Count;
        var tag = tree.Manifest().Files["App/Use.cs"].Settings;
        await tree.SyncAsync();

        Assert.Equal(asked, tree.Msbuild.Started.Count);

        // The project built again - the file its build writes rewritten - is no assembly outside the project's key holds by its
        // id: nothing is asked and its file is kept.
        File.WriteAllBytes(built, MsbuildDouble.Emit("Lib", "namespace Lib { public static class Thing { public static int Older() => 2; } }\n"));
        await tree.SyncAsync();

        Assert.Equal(asked, tree.Msbuild.Started.Count);
        Assert.Equal(tag, tree.Manifest().Files["App/Use.cs"].Settings);

        tree.Write("Lib/Thing.cs", "namespace Lib;\npublic static class Thing { public static int Made() => 1; }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var again = await ExtractAsync(tree, "App/Use.cs");

        Assert.Equal([CodeGraphResolverMarks.InError], again.Dynamic.Select(mark => mark.Kind));
        Assert.Equal([], CSharpTrees.Targets(again, Go, "Make"));
    }

    /// <summary>
    /// A change of code whose build runs an SDK older than C# is bound with, or one that is not on this machine - its project's own, or the whole tree's - runs every test of what is built on it, said once with why; the build
    /// tool is asked nothing of it. A change of a project beside it, or below that root, whose own SDK is one C# is bound with, chooses by what is bound.
    /// </summary>
    [Theory]
    [InlineData("Old", "9.0.305", "its build runs .NET SDK 9.0.305, and C# is bound from .NET SDK 10 on: install .NET SDK 10 or later")]
    [InlineData("", "9.0.305", "its build runs .NET SDK 9.0.305, and C# is bound from .NET SDK 10 on: install .NET SDK 10 or later")]
    [InlineData("Old", "", "cannot be told: 'dotnet --version' failed: A compatible .NET SDK was not found")]
    [InlineData("", "", "cannot be told: 'dotnet --version' failed: A compatible .NET SDK was not found")]
    public async Task AChangeOfCodeWhoseSdkIsTooOldOrNotTold_RunsAllItsTests_SayingWhy(string old, string version, string why)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);

        foreach (var name in new[] { "Old", "New" })
        {
            tree.Project($"{name}/{name}.csproj", new MsbuildProject { BuildWrites = false, Packages = ["xunit.v3"] });
            tree.Write($"{name}/Box.cs", $"namespace {name};\npublic class Box {{ public int Fill() => 1; public int Other() => 2; }}\n");
            tree.Write($"{name}/BoxTests.cs", $"namespace {name};\npublic class BoxTests {{ [Xunit.Fact] public void Fills() {{ _ = new Box().Fill(); }} [Xunit.Fact] public void Others() {{ _ = new Box().Other(); }} }}\n");
        }

        tree.Msbuild.Versions[Path.Combine(tree.Tree, old).TrimEnd(Path.DirectorySeparatorChar)] = version;
        tree.Msbuild.Versions[Path.Combine(tree.Tree, "New")] = "10.0.100";
        tree.Write("New/global.json", "{ \"sdk\": { \"version\": \"10.0.100\" } }\n");
        _ = tree.Msbuild.RunsSdk(Path.Combine(tree.Tree, "New", "New.csproj"), "10.0.100");
        tree.Write(Path.Combine(old, "global.json").Replace('\\', '/'), $"{{ \"sdk\": {{ \"version\": \"{(version.Length > 0 ? version : "10.0.900")}\" }} }}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);

        var affected = Of(new GraphAffecting("Old/Box.cs"));
        var lacking = Assert.Single(affected.Lacking);
        Assert.Contains(why, lacking.Lack.Why, StringComparison.Ordinal);
        Assert.Contains("Old/BoxTests.cs", lacking.Files);
        Assert.DoesNotContain(tree.Msbuild.Started, request => request.Arguments.Any(argument => argument.Contains("Old.csproj", StringComparison.Ordinal)));

        Assert.Equal(["Old.BoxTests"], lacking.Types.Select(type => $"{type.Scope}.{string.Join('.', type.Types)}").Where(type => type.EndsWith("Tests", StringComparison.Ordinal)));

        var beside = Of(new GraphAffecting("New/Box.cs") { Id = "csharp:/New/New.Box.Fill()" });
        Assert.Empty(beside.Lacking);
        Assert.Equal(["csharp:/New/New.BoxTests.Fills()"], AffectedTree.Named(beside.Tests));

        CodebaseAffected Of(GraphAffecting change) => CodebaseAffected.Of(queries, [change], [CodebaseAffected.Before(queries, queries, [change])]);
    }

    /// <summary>
    /// A changed file another program holds as the graph is synced runs every test of its project, said with what held it, whatever its language and with no resolver to say so; read by the next sync, it is no lack of its project.
    /// </summary>
    [Fact]
    public async Task AChangeOfAFileAnotherProgramHolds_RunsAllItsTests_UntilItIsRead()
    {
        using var tree = await CodebaseGraphTree.ByNamesAsync(
            "python",
            ("app/pyproject.toml", "[project]\nname = \"app\"\n"),
            ("app/box.py", "def fill():\n    return 1\n"),
            ("app/test_box.py", "def test_fills():\n    assert True\n\n\ndef test_others():\n    assert True\n"));
        tree.Write("app/box.py", "def fill():\n    return 22\n");
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        watch.Before = (method, arguments) =>
        {
            if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] is string path && Path.GetFileName(path) == "box.py")
            {
                throw new IOException("it is used by another process");
            }
        };
        await tree.WithFiles(files).SyncAsync();

        var held = await OfAsync();
        Assert.Equal(["python:app.test_box.test_fills", "python:app.test_box.test_others"], AffectedTree.Named(held.Tests));
        Assert.Equal([(GraphAffectedDoubts.Lacking, "app/pyproject.toml"), (GraphAffectedDoubts.NotRead, "app/box.py")], held.Doubts.Select(doubt => (doubt.Kind, doubt.Path)));
        Assert.EndsWith("it could not be read: it is used by another process", held.Doubts[1].Why, StringComparison.Ordinal);

        watch.Before = null;
        await tree.SyncAsync();
        var read = await OfAsync();
        Assert.Empty(read.Lacking);
        Assert.Empty(read.Tests);

        async Task<CodebaseAffected> OfAsync()
        {
            var queries = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
            var change = new GraphAffecting("app/box.py");
            return CodebaseAffected.Of(queries, [change], [CodebaseAffected.Before(queries, queries, [change])]);
        }
    }

    /// <summary>
    /// Generated code the graph keeps out (<c>generated: exclude</c>) that its project compiles is never asked of its
    /// resolver: it keeps the extract its implementation read, and what it reaches is the project's, as the project's compiler
    /// binds it, kept on the project's file and linked from the project - never a doubt by the names it says; and a sync after
    /// it, nothing moved, asks the build tool nothing and links nothing again, every file's extract and tag kept.
    /// </summary>
    [Fact]
    public async Task AGeneratedFileTheGraphKeepsOut_KeepsWhatItsImplementationRead_AndASyncNothingMovedInBindsNothing()
    {
        using var tree = await CodebaseGraphTree.CreateAsync(CodebaseGraphShape.Default with { ExcludeGenerated = true });
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false });
        tree.Write("App/Box.cs", "public class Box { public void Fill() { } }\n");
        tree.Write("App/Made.g.cs", "// <auto-generated/>\npublic class Made { public void Make() { new Box().Fill(); } }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var made = tree.Manifest().Files["App/Made.g.cs"];

        Assert.Equal(CodeFileStates.Generated, made.State);
        Assert.False(made.Settings?.StartsWith(CodeGraphResolvers.Failed, StringComparison.Ordinal) == true, made.Settings);
        Assert.Contains(tree.Store.ReadGraphExtract(tree.Run.GraphExtractFile(made.Extract!), out _, out _)!.Extract.Nodes, node => node.Id == "csharp:Made");

        var queries = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        var fill = new GraphAffecting("App/Box.cs") { Id = "csharp:/App/Box.Fill()" };
        var affected = CodebaseAffected.Of(queries, [fill], [CodebaseAffected.Before(queries, queries, [fill])]);


        // The member that calls it does, whose own code the call is: the project itself reaches nothing, and nothing names the member: no written code calls Fill,
        // which is said to be called by that member alone, and never of the file kept out.
        var project = queries.ExtractOf("App/App.csproj")!;
        var make = CodeGraphGeneratedMember.Of("App", "M:Made.Make");

        Assert.Empty(project.Built!.Reaches);
        Assert.Contains("csharp:/App/Box.Fill()", CSharpTrees.Led(project.Built));
        Assert.Empty(queries.Edges("csharp:/App/Box.Fill()").Callers);
        Assert.Equal([make], queries.MadeNaming("csharp:/App/Box.Fill()", GraphRelations.Edges(GraphRelations.Callers)).Select(card => card.Id));
        Assert.Empty(queries.ReferencesTo(make, GraphRelations.Edges(GraphRelations.Users)));

        var asked = tree.Msbuild.Started.Count;
        var files = tree.Manifest().Files.Select(file => (file.Key, file.Value.Settings, file.Value.Extract)).ToList();
        var again = await tree.SyncAsync();

        Assert.Equal(asked, tree.Msbuild.Started.Count);
        Assert.Null(again.Resolved);
        Assert.Equal(files, tree.Manifest().Files.Select(file => (file.Key, file.Value.Settings, file.Value.Extract)));
    }

    /// <summary>
    /// Generated code the graph linked and then keeps out - <c>generated: exclude</c> set after a sync bound it - holds the
    /// extract its implementation reads, read again as the graph comes to keep it out, never what its resolver bound of it
    /// (or bound to nothing, where that failed): its tag no resolver's, so no sync takes it as moved, and a sync after it asks
    /// and links nothing again.
    /// </summary>
    [Fact]
    public async Task GeneratedCodeTheGraphComesToKeepOut_IsReadAgainByItsImplementation_NeverKeepsWhatItsResolverBound()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false });
        tree.Write("App/Box.cs", "public class Box { public void Fill() { } }\n");
        tree.Write("App/Made.g.cs", "// <auto-generated/>\npublic class Made { public void Make() { new Box().Fill(); } }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var linked = tree.Manifest().Files["App/Made.g.cs"];

        Assert.True(tree.Store.ReadGraphExtract(tree.Run.GraphExtractFile(linked.Extract!), out _, out _)!.Extract.Bound);

        await tree.Shaped(CodebaseGraphShape.Default with { ExcludeGenerated = true }).SyncAsync();
        var made = tree.Manifest().Files["App/Made.g.cs"];
        var read = tree.Store.ReadGraphExtract(tree.Run.GraphExtractFile(made.Extract!), out _, out _)!.Extract;

        Assert.Equal(CodeFileStates.Generated, made.State);
        Assert.NotEqual(linked.Settings, made.Settings);
        Assert.False(read.Bound);
        Assert.Contains(read.Nodes, node => node.Id == "csharp:Made");

        var asked = tree.Msbuild.Started.Count;
        var files = tree.Manifest().Files.Select(file => (file.Key, file.Value.Settings, file.Value.Extract)).ToList();
        var again = await tree.SyncAsync();

        Assert.Equal((asked, 0), (tree.Msbuild.Started.Count, again.Extracted));
        Assert.Null(again.Resolved);
        Assert.Equal(files, tree.Manifest().Files.Select(file => (file.Key, file.Value.Settings, file.Value.Extract)));
    }

    /// <summary>
    /// An agent's view binds again what its worktree changed alone: a worktree that holds what the base's tree holds keeps
    /// every binding the base holds - its files under another root, an assembly one holds in its own checkout and references,
    /// its projects built and its generators run under another view's place, what a generator writes there for one, the key
    /// file one is signed with found in the folder its build writes to there - and one that changes a file's body binds again that
    /// file, and no other. Red where a project's key names by where the tree stands its
    /// files or the assembly, names what its generator wrote or the key file by where the place the resolver keeps stands, or
    /// takes a source its build writes in that place - below the main checkout's tree, never below a worktree's - for a file
    /// the tree lists: every C# file of the project was bound again in every view, and its extract kept once more.
    /// </summary>
    [Fact]
    public async Task AView_BindsAgainTheFileItsWorktreeChanged_AndNoOther()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        var key = CSharpTrees.StrongNameKey();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("Lib/Lib.csproj");
        tree.Write("Lib/Lib.cs", "namespace Lib;\n\npublic static class Adds\n{\n    public static int One() => 1;\n}\n");
        tree.Write("Lib/More.cs", "namespace Lib;\n\npublic static class More\n{\n    public static int Two() => Adds.One() + 1;\n}\n");
        tree.Project("App/App.csproj", new MsbuildProject { References = ["../Lib/Lib.csproj"] });
        tree.Write("App/App.cs", "namespace App;\n\npublic static class Runs\n{\n    public static int Three() => Lib.More.Two() + 1;\n}\n");
        tree.WriteBytes("held/Api.dll", MsbuildDouble.Emit("Api", "namespace Api { public static class Thing { public static int Make() => 1; } }\n"));
        tree.Project("Apart/Apart.csproj", new MsbuildProject { Assemblies = ["../held/Api.dll"] });
        tree.Write("Apart/Words.cs", "using System.Text.RegularExpressions;\n\nnamespace Apart;\n\npublic static partial class Words\n{\n    [GeneratedRegex(\"a+\")]\n    private static partial Regex As();\n\n    public static bool Has(string text) => As().IsMatch(text) && Api.Thing.Make() == 1;\n}\n");
        tree.Write("Apart/Apart.cs", "namespace Apart;\n\npublic static class Alone\n{\n    public static int Four() => 4;\n}\n");
        Signed(Path.Combine(tree.Tree, "Apart", "Apart.csproj"));
        await tree.CommitAsync();
        await tree.SyncAsync();
        var worktree = await tree.WorktreeAsync("w");
        Signed(Path.Combine(worktree, "Apart", "Apart.csproj"));
        await tree.SyncViewAsync("w", worktree);

        foreach (var path in new[] { "Lib/Lib.cs", "Lib/More.cs", "App/App.cs", "Apart/Apart.cs", "Apart/Words.cs" })
        {
            Assert.DoesNotContain((await ExtractAsync(tree, path)).Dynamic, mark => CodeGraphResolverMarks.IsOne(mark.Kind));
        }

        Assert.Empty(tree.View("w").Files);

        // It alone: a body shows no other file anything, so the compiler binds each as it did.
        CodebaseGraphTree.WriteIn(worktree, "Lib/Lib.cs", "namespace Lib;\n\npublic static class Adds\n{\n    public static int One() => 2;\n}\n");
        await tree.SyncViewAsync("w", worktree);

        Assert.Equal(["Lib/Lib.cs"], tree.View("w").Files.Keys);

        CodebaseGraphTree.WriteIn(worktree, "Lib/Lib.cs", "namespace Lib;\n\npublic static class Adds\n{\n    public static int One() => 1;\n}\n");
        CodebaseGraphTree.WriteIn(worktree, "Apart/Apart.cs", "namespace Apart;\n\npublic static class Alone\n{\n    public static int Four() => 5;\n}\n");
        await tree.SyncViewAsync("w", worktree);

        Assert.Equal(["Apart/Apart.cs"], tree.View("w").Files.Keys);

        // The one apart is signed with one key in every tree, for another is another assembly's identity: the key its build finds in the folder it writes its assembly to, in the place the resolver
        // keeps of each view: the folder its compiler looks at first, the project's, holds none.
        void Signed(string project) => tree.Msbuild.Amends(project, arguments =>
        {
            var written = CSharpCompilations.Parse(arguments, Path.GetDirectoryName(project)!).OutputDirectory;
            Directory.CreateDirectory(written);
            File.WriteAllBytes(Path.Combine(written, "signing.snk"), key);
            return [.. arguments, "/keyfile:signing.snk"];
        });
    }

    /// <summary>
    /// A sync of an agent's view that stops leaves nothing the next takes for the view's own: an assembly outside the tree moved
    /// and no file changed, a sync stopped before each write it makes in turn - of the resolver's records, its index, the
    /// extracts, the view - is followed by one that binds the worktree's file as a view made anew does. Red where the resolver's
    /// index stands for the tree by its files alone: stopped between that and the view's record, the view keeps the binding it had.
    /// </summary>
    /// <param name="restarted">Whether a process that begins after syncs the view again.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AViewsSyncStoppedAtEachWrite_IsFollowedByOneThatBindsAsAViewMadeAnew(bool restarted)
    {
        using var outside = new TempDirectory();
        var api = outside.Combine("Api.dll");
        byte[] was = MsbuildDouble.Emit("Api", "namespace Api { public static class Thing { public static int Make() => 1; } }\n"), now = MsbuildDouble.Emit("Api", "namespace Api { public static class Other { } }\n");
        File.WriteAllBytes(api, was);
        using var tree = await CodebaseGraphTree.CreateAsync();
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Assemblies = [api] });
        tree.Write("App/App.cs", "namespace App;\n\npublic static class Runs\n{\n    public static int Go() => Api.Thing.Make();\n}\n");
        await tree.CommitAsync();
        await tree.WithFiles(files).SyncAsync();
        var worktree = await tree.WorktreeAsync("w");
        await tree.SyncViewAsync("w", worktree);
        var before = Bound();
        File.WriteAllBytes(api, now);
        await tree.DropAsync("w");
        await tree.SyncViewAsync("w", worktree);
        var anew = Bound();
        Assert.NotEqual(before, anew);
        var stops = 0;

        for (var at = 1; ; at++)
        {
            File.WriteAllBytes(api, was);
            await tree.SyncViewAsync("w", worktree);
            Assert.Equal(before, Bound());

            File.WriteAllBytes(api, now);
            var writes = 0;
            watch.Before = (method, _) =>
            {
                if (Writes.Any(write => method.StartsWith(write, StringComparison.Ordinal)) && Interlocked.Increment(ref writes) == at)
                {
                    throw new OperationCanceledException(new CancellationToken(canceled: true));
                }
            };
            var stopped = await Record.ExceptionAsync(() => tree.SyncViewAsync("w", worktree));
            watch.Before = null;

            if (writes < at)
            {
                Assert.Null(stopped);
                break;
            }

            stops += stopped is OperationCanceledException ? 1 : 0;

            if (restarted)
            {
                tree.Restarted();
            }

            await tree.SyncViewAsync("w", worktree);
            Assert.True(anew == Bound(), $"stopped before write {at}: {Bound()}");
        }

        // The premise: it was stopped at more than the writes of the resolver alone.
        Assert.True(stops > 3, $"{stops} stops");

        string Bound() => (tree.View("w").Files.GetValueOrDefault("App/App.cs") ?? tree.Manifest().Files["App/App.cs"]).Settings!;
    }

    /// <summary>
    /// A source written while a sync reads the tree and put back exactly before the next keeps nothing of the text between:
    /// written before each reading of it in turn - the sync's own, the compiler's, the one of what its metadata holds - the next
    /// sync leaves every file bound, and the metadata a project's generators are given, as they are of the text as it stands.
    /// Red where what a compiler read is kept by the blob the listing gave the file before it.
    /// </summary>
    /// <param name="path">The source written.</param>
    /// <param name="restarted">Whether a process that begins after makes the next sync.</param>
    [Theory]
    [InlineData("App/App.cs", false)]
    [InlineData("App/App.cs", true)]
    [InlineData("Lib/Lib.cs", false)]
    [InlineData("Lib/Lib.cs", true)]
    public async Task ASourceWrittenAsASyncReadsIt_AndPutBack_IsBoundAsItStands(string path, bool restarted)
    {
        const string App = "namespace App;\n\npublic static class Runs\n{\n    public static int Go() => Lib.Adds.One();\n}\n";
        const string Lib = "namespace Lib;\n\npublic static class Adds\n{\n    public static int One() => 1;\n\n    public static int Two() => 2;\n}\n";
        using var tree = await CodebaseGraphTree.CreateAsync();
        var (files, watch) = CodebaseGraphServiceTests.Watched.Over(tree.Harness.FileSystem);
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Msbuild.Generator("Shop.Generators", ("Made.g.cs", "namespace App;\npublic static class Made { }\n"));
        tree.Project("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false });
        tree.Write("Lib/Lib.cs", Lib);
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"], Packages = ["Shop.Generators"] });
        tree.Write("App/App.cs", App);
        await tree.CommitAsync();
        await tree.WithFiles(files).SyncAsync();
        var stood = path == "App/App.cs" ? App : Lib;
        var (bound, metadata) = (Bound(), Metadata());
        var full = Path.GetFullPath(path, tree.Tree);
        var kept = 0;

        for (var at = 1; ; at++)
        {
            tree.Write(path, stood.Replace("One()", "Three()", StringComparison.Ordinal));
            await tree.SyncAsync();
            Assert.NotEqual(bound, Bound());

            tree.Write(path, stood);
            var reads = 0;
            watch.Before = (method, arguments) =>
            {
                if (method == nameof(DssHarness.Core.FileSystem.IFileSystem.OpenRead) && arguments?[0] is string opened && Path.GetFullPath(opened) == full && Interlocked.Increment(ref reads) == at)
                {
                    File.WriteAllText(full, stood.Replace("Adds.One()", "Adds.Two()", StringComparison.Ordinal).Replace("int One()", "long One()", StringComparison.Ordinal));
                }
            };
            await tree.SyncAsync();
            watch.Before = null;

            if (reads < at)
            {
                break;
            }

            kept++;
            tree.Write(path, stood);

            if (restarted)
            {
                tree.Restarted();
            }

            await tree.SyncAsync();
            Assert.True(bound == Bound(), $"written before reading {at}:\n{Bound()}\nwhere the text as it stands gives\n{bound}");
            Assert.True(metadata.SequenceEqual(Metadata()), $"written before reading {at}");
        }

        // The premise: a compiler read it after the sync's own reading.
        Assert.True(kept > 1, $"{kept} readings");

        string Bound() => string.Join('\n', tree.Manifest().Files.OrderBy(file => file.Key, StringComparer.Ordinal).Select(file => $"{file.Key} {file.Value.Blob} {file.Value.Settings}"));

        byte[] Metadata() => File.ReadAllBytes(Assert.Single(Directory.GetFiles(tree.Run.GraphResolvedDirectory(CodebaseGraphService.BaseView), "Lib.dll", SearchOption.AllDirectories)));
    }

    /// <summary>What the name of each call of a file system that writes begins with.</summary>
    private static readonly string[] Writes = ["Write", "Append", "Create", "Delete", "Move", "Replace"];

    /// <summary>
    /// What an agent's view serves of the base names no place of the main checkout: a project compiled without one whose build
    /// is not read - and whose generators, the SDK's regular-expression one every build runs, ran without it - has one key in
    /// every tree, so the view answers with the base's binding of its file. Why is said once, as every tree says it: the file
    /// the other project may write, and the build tool's error line that file is named in after a colon and a space, from the
    /// tree's root; the doubt of the code in error and the mark of what the generators wrote say that one text. Red where a
    /// reason is said as the build tool gave it - in what the generators ran without, or past a space -: the key holds the
    /// main checkout's path, the view binds the file again, and the agent of another tree is told that path.
    /// </summary>
    [Fact]
    public async Task WhatAViewServesOfTheBase_SaysWhy_WithNoPlaceOfTheMainCheckout()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Write("Lib/Lib.csproj", "not a project\n");
        tree.Write("Lib/Thing.cs", Lib);
        tree.WriteBytes("Lib/kept/Lib.dll", MsbuildDouble.Emit("Lib", Lib));
        tree.Project("App/App.csproj", new MsbuildProject { Assemblies = ["../Lib/kept/Lib.dll"] });
        tree.Write("App/Use.cs", UseLib);
        await tree.CommitAsync();
        await tree.SyncAsync();
        var worktree = await tree.WorktreeAsync("w");
        await tree.SyncViewAsync("w", worktree);

        Assert.DoesNotContain("App/Use.cs", tree.View("w").Files.Keys);
        var marks = (await ExtractAsync(tree, "App/Use.cs")).Dynamic;
        const string Generators = "its build for net10.0 is compiled without what its generators write: they ran without ";
        var generated = Assert.Single(marks, mark => mark.Kind == CodeGraphResolverMarks.PartlyBound).Why;
        Assert.StartsWith($"{Generators}the project 'Lib/Lib.csproj' it references: it may write 'Lib/kept/Lib.dll', which none of its builds tells; ", generated, StringComparison.Ordinal);
        var why = generated[Generators.Length..];
        Assert.Contains(": Lib/Lib.csproj(1,1): error MSB4025: The project file could not be loaded.", why, StringComparison.Ordinal);
        Assert.EndsWith($" - its build is compiled without {why}", Assert.Single(marks, mark => mark.Kind == CodeGraphResolverMarks.InError).Why, StringComparison.Ordinal);
        Assert.All(marks, mark => Assert.DoesNotContain(tree.Tree, mark.Why, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A worktree that holds what the base's tree holds keeps every binding the base holds wherever it stands: in a folder
    /// whose name sorts before the main checkout's, and in one whose name sorts after it. Its project writes its assembly
    /// below its tree and is compiled into what the resolver keeps of it, which stands in the main checkout. Red where a
    /// project's key orders the files its builds write by their paths before they are named by where they stand in the tree:
    /// one worktree of the two then had another key than the base's, and held every C# file of its own.
    /// </summary>
    /// <param name="before">What the name of the folder the worktree stands in begins with: a temporary directory's is hexadecimal.</param>
    [Theory]
    [InlineData("-")]
    [InlineData("z")]
    public async Task AWorktreeThatHoldsWhatTheBaseHolds_KeepsItsBindings_WhereverItStands(string before)
    {
        using var tree = await CodebaseGraphTree.RepositoryAsync(
            ("src/Adds.cs", "namespace Lib;\n\npublic static class Adds\n{\n    public static int One() => 1;\n}\n"));
        using var stands = new TempDirectory(TestHost.TemporaryRoot, before);
        var worktree = stands.Combine("w");
        await tree.RunGitAsync("worktree", "add", "--detach", worktree);

        await tree.SyncViewAsync("w", worktree);

        Assert.StartsWith(CSharpResolver.Tag, tree.Manifest().Files["src/Adds.cs"].Settings, StringComparison.Ordinal);
        Assert.Empty(tree.View("w").Files);
    }

    /// <summary>
    /// A view dropped takes with it what its resolvers kept of its worktree's projects - the records of what C#'s build tool
    /// said of them - and leaves the base's, which the base's next sync reads.
    /// </summary>
    [Fact]
    public async Task ADroppedView_TakesWhatItsResolversKeptOfItsWorktree_AndLeavesTheBases()
    {
        using var tree = await TreeAsync(new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }, UseLib);
        var worktree = await tree.WorktreeAsync("w");
        await tree.SyncViewAsync("w", worktree);
        var kept = Path.Combine(tree.Run.GraphResolvedDirectory(CodebaseGraphService.BaseView), CSharpExtractor.Name, "projects");

        Assert.NotEmpty(Directory.GetFiles(Path.Combine(tree.Run.GraphResolvedDirectory("w"), CSharpExtractor.Name, "projects")));

        await tree.DropAsync("w");

        Assert.False(Directory.Exists(tree.Run.GraphResolvedDirectory("w")));
        Assert.NotEmpty(Directory.GetFiles(kept));
    }

    /// <summary>
    /// A tree of two projects - <c>Lib</c>, and <c>App</c> of <paramref name="app"/> whose one file is <paramref name="use"/> -
    /// over this build's implementations, committed and synced, its C# bound through the build tool's double.
    /// </summary>
    private static async Task<CodebaseGraphTree> TreeAsync(MsbuildProject app, string use)
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false });
        tree.Write("Lib/Thing.cs", Lib);
        tree.Project("App/App.csproj", app);
        tree.Write("App/Use.cs", use);
        await tree.CommitAsync();
        await tree.SyncAsync();
        return tree;
    }

    /// <summary>
    /// What a project's own code reaches is kept by the graph's store with the project's file, as any extract is: a sync after
    /// it by a process begun again, nothing moved, asks the build tool nothing - <c>dotnet</c> only which SDK the tree's build
    /// runs, which each run asks once - and leaves each entry as it was; and a change of the generated file the graph keeps out has the project's own code read again, what the project file's own text was read
    /// with as it was. Red where what a file was read with is compared with the resolver's tag among it, which reads each
    /// project file again at every sync and loses what its own code reaches.
    /// </summary>
    [Fact]
    public async Task WhatAProjectsOwnCodeReaches_IsKeptByTheStoreWithItsProjectFile_AndReadAgainAsItsGeneratedFileMoves()
    {
        using var tree = await CodebaseGraphTree.CreateAsync(CodebaseGraphShape.Default with { ExcludeGenerated = true });
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("Lib/Lib.csproj", new MsbuildProject { BuildWrites = false });
        tree.Write("Lib/Thing.cs", Lib);
        tree.Write("Lib/Far.cs", "namespace Lib;\npublic static class Far { public static int Go() => 1; }\n");
        tree.Write("Lib/Made.g.cs", "// <auto-generated/>\nnamespace Lib;\npublic static class Made { public static int Run() => Thing.Make(); }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var first = tree.Manifest();
        var project = first.Files["Lib/Lib.csproj"];
        var asked = tree.Msbuild.Started.Count;

        Assert.NotNull(CodeGraphReadings.BuiltBy(project.Settings));
        Assert.Contains("csharp:/Lib/Lib.Thing.Make()", CSharpTrees.Led((await ExtractAsync(tree, "Lib/Lib.csproj")).Built!));

        await tree.Restarted().SyncAsync();

        // A process begun again asks dotnet which SDK the tree's build runs, once a run (CSharpCompilers.SdkAsync), and the
        // build tool nothing.
        Assert.Equal(["--version", "--info"], tree.Msbuild.Started.Skip(asked).Select(request => string.Join(' ', request.Arguments)));
        Assert.Equal(first.Files.Select(file => (file.Key, file.Value.Extract, file.Value.Settings)), tree.Manifest().Files.Select(file => (file.Key, file.Value.Extract, file.Value.Settings)));

        tree.Write("Lib/Made.g.cs", "// <auto-generated/>\nnamespace Lib;\npublic static class Made { public static int Run() => Far.Go(); }\n");
        await tree.SyncAsync();
        var moved = (await ExtractAsync(tree, "Lib/Lib.csproj")).Built!;

        Assert.Contains("csharp:/Lib/Lib.Far.Go()", CSharpTrees.Led(moved));
        Assert.DoesNotContain("csharp:/Lib/Lib.Thing.Make()", CSharpTrees.Led(moved));
        Assert.Equal(["Lib/Made.g.cs"], moved.Files);
        Assert.Equal(CodeGraphReadings.Read(project.Settings), CodeGraphReadings.Read(tree.Manifest().Files["Lib/Lib.csproj"].Settings));
    }

    /// <summary>The extract of <paramref name="path"/> the base's graph holds as its last sync left it.</summary>
    private static async Task<FileExtract> ExtractAsync(CodebaseGraphTree tree, string path) => (await tree.CheckAsync(null, null)).Read.Extract(path)!;

    /// <summary>
    /// A repository's targets file that declares an item type of its own, naming a file outside the project's folder that
    /// imports it: the type is listed of the project's preprocessed project and asked of its design-time build, so a change of
    /// that file - nothing else moved - asks the project again, its properties and its compiler command line, its item types
    /// kept, nothing they read moved; a change of the targets file lists them again; and a sync after it, nothing moved, asks
    /// the build tool nothing. Red where a table of item types is asked in place of the ones the build declares, or where the
    /// item types are listed again at every ask.
    /// </summary>
    [Fact]
    public async Task ARepositorysTargetsDeclaringItsOwnItemType_WatchesItsFileOutsideTheProjectsFolder_AndItsChangeAsksTheProjectAgain()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Write("build/Prices.targets", "<Project>\n  <ItemGroup>\n    <ShopPrices Include=\"$(MSBuildThisFileDirectory)../data/prices.txt\" />\n  </ItemGroup>\n</Project>\n");
        tree.Write("data/prices.txt", "one\n");
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["../build/Prices.targets"] });
        tree.Write("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => 1; }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var app = Path.Combine(tree.Tree, "App", "App.csproj");

        Assert.Single(tree.Msbuild.Started, request => request.Arguments.Count > 6 && MsbuildDouble.Given(request)[6].StartsWith("-pp:", StringComparison.Ordinal));

        var asked = tree.Msbuild.Started.Count;
        tree.Write("data/prices.txt", "two\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        var again = tree.Msbuild.Started.Skip(asked).ToList();

        Assert.Equal([("msbuild", app), ("msbuild", app)], again.Select(request => (MsbuildDouble.Verb(request), MsbuildDouble.Given(request)[1])));
        Assert.Equal("-t:Compile", MsbuildDouble.Given(again[1])[6]);
        Assert.DoesNotContain(again, request => MsbuildDouble.Given(request)[6].StartsWith("-pp:", StringComparison.Ordinal));

        asked = tree.Msbuild.Started.Count;
        tree.Write("build/Prices.targets", "<Project>\n  <ItemGroup>\n    <ShopPrices Include=\"$(MSBuildThisFileDirectory)../data/prices.txt\" />\n    <ShopPrices Include=\"$(MSBuildThisFileDirectory)../data/more.txt\" />\n  </ItemGroup>\n</Project>\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        again = [.. tree.Msbuild.Started.Skip(asked)];

        Assert.Equal([("msbuild", app), ("msbuild", app), ("msbuild", app), ("msbuild", app)], again.Select(request => (MsbuildDouble.Verb(request), MsbuildDouble.Given(request)[1])));
        Assert.StartsWith("-pp:", MsbuildDouble.Given(again[1])[6], StringComparison.Ordinal);
        Assert.Equal("-getProperty:TargetPath", MsbuildDouble.Given(again[2])[6]);
        Assert.Equal("-t:Compile", MsbuildDouble.Given(again[3])[6]);

        asked = tree.Msbuild.Started.Count;
        await tree.SyncAsync();

        Assert.Equal(asked, tree.Msbuild.Started.Count);
    }

    /// <summary>
    /// A file outside the tree an item of the repository's targets file names - the tree declares its item, so it is the
    /// tree's input though no listing holds it - is watched by its content: rewritten, no file of the tree moved, it asks the
    /// project again, its properties and its compiler command line, its item types kept; and a sync after it, nothing moved,
    /// asks the build tool nothing. Red where a file outside the tree is watched only where the tree lists it.
    /// </summary>
    [Fact]
    public async Task AFileOutsideTheTreeAnItemOfTheRepositorysTargetsNames_IsWatchedByItsContent_AndItsRewriteAsksTheProjectAgain()
    {
        using var outside = new TempDirectory();
        var rates = outside.Combine("rates.txt");
        File.WriteAllText(rates, "one\n");
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Write("build/Rates.targets", $"<Project>\n  <ItemGroup>\n    <ShopRates Include=\"{rates}\" />\n  </ItemGroup>\n</Project>\n");
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["../build/Rates.targets"] });
        tree.Write("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => 1; }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var app = Path.Combine(tree.Tree, "App", "App.csproj");
        var asked = tree.Msbuild.Started.Count;

        File.WriteAllText(rates, "two\n");
        await tree.SyncAsync();

        var again = tree.Msbuild.Started.Skip(asked).ToList();

        Assert.Equal([("msbuild", app), ("msbuild", app)], again.Select(request => (MsbuildDouble.Verb(request), MsbuildDouble.Given(request)[1])));
        Assert.Equal("-t:Compile", MsbuildDouble.Given(again[1])[6]);

        asked = tree.Msbuild.Started.Count;
        await tree.SyncAsync();

        Assert.Equal(asked, tree.Msbuild.Started.Count);
    }

    /// <summary>
    /// A glob of the repository's targets file taking files outside the project's folder: the folder of each file it takes is
    /// watched, so a file that comes there - no file an item named moved - asks the project again, its properties and its
    /// compiler command line, its item types kept; and that file is an item since, its change asking the project again. Red
    /// where only the files an item names are watched, never the folders its glob takes them of.
    /// </summary>
    [Fact]
    public async Task AGlobOfTheRepositorysTargetsOutsideTheProjectsFolder_WatchesTheFoldersItTakesOf_AndAFileComingThereAsksTheProjectAgain()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Write("build/Prices.targets", "<Project>\n  <ItemGroup>\n    <ShopPrices Include=\"$(MSBuildThisFileDirectory)../data/*.txt\" />\n  </ItemGroup>\n</Project>\n");
        tree.Write("data/prices.txt", "one\n");
        tree.Project("App/App.csproj", new MsbuildProject { BuildWrites = false, Imports = ["../build/Prices.targets"] });
        tree.Write("App/Use.cs", "namespace App;\npublic static class Use { public static int Go() => 1; }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var app = Path.Combine(tree.Tree, "App", "App.csproj");
        var asked = tree.Msbuild.Started.Count;

        tree.Write("data/more.txt", "two\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        var again = tree.Msbuild.Started.Skip(asked).ToList();

        Assert.Equal([("msbuild", app), ("msbuild", app)], again.Select(request => (MsbuildDouble.Verb(request), MsbuildDouble.Given(request)[1])));
        Assert.Equal("-t:Compile", MsbuildDouble.Given(again[1])[6]);

        asked = tree.Msbuild.Started.Count;
        tree.Write("data/more.txt", "three\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        Assert.Equal(["-t:Compile"], tree.Msbuild.Started.Skip(asked).Skip(1).Select(request => MsbuildDouble.Given(request)[6]));
    }

    /// <summary>
    /// A project of the tree an item names outside the project's folder - its reference to another project - is watched as
    /// the project it is, never its folder: a file coming into the referenced project's folder asks that project of its build
    /// tool again, never the one that references it; its generators run again, and then those of the one that references it,
    /// which are given its metadata, where a public type it now declares is another's to read. Red where the folder of a
    /// project an item names is watched.
    /// </summary>
    [Fact]
    public async Task AProjectAnItemNames_IsWatchedAsTheProjectItIs_SoAFileComingIntoItsFolderAsksItAlone()
    {
        using var tree = await TreeAsync(new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }, UseLib);
        var asked = tree.Msbuild.Started.Count;

        tree.Write("Lib/More.cs", "namespace Lib;\npublic static class More { public static int Make() => 2; }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();

        var again = tree.Msbuild.Started.Skip(asked).ToList();

        Assert.Equal([Path.Combine(tree.Tree, "Lib", "Lib.csproj")], again.Where(request => MsbuildDouble.Verb(request) == "msbuild").Select(request => MsbuildDouble.Given(request)[1]).Distinct());
        Assert.Equal([("exec", Path.Combine(tree.Tree, "Lib")), ("exec", Path.Combine(tree.Tree, "App"))], again.Where(request => MsbuildDouble.Verb(request) != "msbuild").Select(request => (MsbuildDouble.Verb(request), request.WorkingDirectory)));
    }

    /// <summary>
    /// A file of a project whose build does not read - its build tool gives no command line of it - is bound by no compiler: a change of
    /// it is answered naming the project once, taken whole, with the build tool's own words, and reaches no test, as it has none and nothing is built on it; code that loads an assembly
    /// by a name is no reference to it, and is said of nowhere.
    /// </summary>
    [Fact]
    public async Task AProjectWhoseBuildDoesNotRead_IsNamedOnce_WithWhy_AndItsChangeReachesNoTestItDoesNotHave()
    {
        const string Failed = "Gone.csproj : error MSB4057: The target \"Compile\" does not exist.";
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("App/App.csproj", CodebaseGraphTree.RepositoryBuild);
        tree.Project("Gone/Gone.csproj");
        tree.Msbuild.Fail(Path.Combine(tree.Tree, "Gone", "Gone.csproj"), MsbuildStep.CommandLine, Failed);
        tree.Write("App/Plugins.cs", "using System.Reflection;\n\npublic static class Plugins\n{\n    public static Type[] Other() => Assembly.Load(\"Elsewhere\").GetTypes();\n}\n");
        tree.Write("App/PluginsTests.cs", "public class PluginsTests\n{\n    [Xunit.Fact] public void Other() { _ = Plugins.Other(); }\n}\n");
        tree.Write("Gone/Clock.cs", "public sealed class Clock { public int Tick() => 1; }\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = new CodebaseGraphQueries((await tree.CheckAsync(null, null)).Read);
        var tick = new GraphAffecting("Gone/Clock.cs") { Id = "csharp:Clock.Tick()" };
        var affected = CodebaseAffected.Of(queries, [tick], [CodebaseAffected.Before(queries, queries, [tick])]);

        var doubt = Assert.Single(affected.Doubts);
        Assert.Equal((GraphAffectedDoubts.Lacking, "Gone/Gone.csproj"), (doubt.Kind, doubt.Path));
        Assert.Contains(Failed, doubt.Why, StringComparison.Ordinal);
        Assert.Empty(affected.Tests);
        Assert.Empty(affected.Unbounded);
        Assert.Equal([tick], affected.Untested);
    }

    /// <summary>
    /// A sync judges once what each resolver read for the tree (<see cref="ICodeGraphResolver.JudgeAsync"/>): whether it moved and
    /// the bind that follows read one judgement, each project held to what its build read once - each project's restore's
    /// assets judged once by a sync a restore run outside the graph moved, which binds again, and read beside that only where
    /// what may have written them since is asked: as the project is readied, under the bind's hold of it, and as its
    /// generators are told. Where the graph's own restore of a project ran, they are judged again after it, as it may have
    /// written them, and the project is recorded by what it wrote: a sync after it asks the build tool nothing, and reads
    /// each once. Red where a project is judged twice with no restore between.
    /// </summary>
    [Fact]
    public async Task WhatEachResolverReadForTheTree_IsJudgedOnceASync_AndReadAgainOnlyAfterItsRestoreRan()
    {
        using var tree = await TreeAsync(new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }, UseLib);
        var files = new Opening(tree.Harness.FileSystem);
        tree.WithFiles(files);
        var app = Path.Combine(tree.Tree, "App", "obj", "project.assets.json");
        var lib = Path.Combine(tree.Tree, "Lib", "obj", "project.assets.json");

        await tree.SyncAsync();
        var once = files.Took(app, lib);

        // A process's first judgement, told that nothing changed of the tree the records stand for: each by what it is alone.
        Assert.Equal((1, 1), once);

        File.WriteAllText(app, "{\n  \"version\": 4\n}\n");
        var asked = tree.Msbuild.Started.Count;
        await tree.SyncAsync();

        Assert.NotEqual(asked, tree.Msbuild.Started.Count);
        // App's, judged so again; as it stood before the bind and under its hold, whether a restore wrote it since, and what
        // its generators are told of by. Lib's, judged by what it is, and what its generators are told of by.
        Assert.Equal((6, 2), files.Took(app, lib));

        Directory.Delete(Path.GetDirectoryName(app)!, recursive: true);
        asked = tree.Msbuild.Started.Count;
        await tree.SyncAsync();

        Assert.Contains(tree.Msbuild.Started.Skip(asked), request => MsbuildDouble.Verb(request) == "restore");
        // App's, gone when it was judged: as it stood before the bind and under its hold, judged after the restore by what it is
        // and, being another, by what it says, and what its generators are told of by. Lib's, judged before the restore and after it.
        Assert.Equal((5, 2), files.Took(app, lib));

        asked = tree.Msbuild.Started.Count;
        await tree.SyncAsync();

        Assert.Equal(asked, tree.Msbuild.Started.Count);
        Assert.Equal((1, 1), files.Took(app, lib));
    }

    /// <summary>
    /// A sync holds nothing of the one before it but what the graph keeps: after a project's restore wrote what no process read before,
    /// its sync, and the one after it was put back, leave every static collection of the C# part - in each copy of it, one beside each
    /// compiler the process keeps - as it was. Red where one of them keeps what a tree's restore, assembly or source said, which a
    /// server would hold for every sync it ever ran.
    /// </summary>
    [Fact]
    public async Task ASecondSyncInOneProcess_HoldsNothingOfTheFirst()
    {
        using var tree = await TreeAsync(new MsbuildProject { BuildWrites = false, References = ["../Lib/Lib.csproj"] }, UseLib);
        var app = Path.Combine(tree.Tree, "App", "obj", "project.assets.json");

        await tree.SyncAsync();
        var restored = File.ReadAllText(app);
        var statics = CSharpPartStatics.Fields();
        var held = CSharpPartStatics.Held(statics);
        Assert.NotEmpty(held);

        foreach (var text in new[] { $"{{ \"version\": 4, \"of\": \"{Guid.NewGuid():N}\" }}\n", restored })
        {
            var asked = tree.Msbuild.Started.Count;
            File.WriteAllText(app, text);
            await tree.SyncAsync();

            // The premise: the sync read the project again, by what its restore's assets say now.
            Assert.NotEqual(asked, tree.Msbuild.Started.Count);
            Assert.Equal(held, CSharpPartStatics.Held(statics));
        }
    }

    /// <summary>The file system, keeping each file opened to be read, by its path, until it is asked how often two were.</summary>
    private sealed class Opening(DssHarness.Core.FileSystem.IFileSystem inner) : PassThroughFileSystem(inner)
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<string> _opened = new();

        /// <summary>How often <paramref name="app"/> and <paramref name="lib"/> were opened since it was last asked, each opened file forgotten.</summary>
        public (int App, int Lib) Took(string app, string lib)
        {
            var opened = new List<string>();

            while (_opened.TryDequeue(out var path))
            {
                opened.Add(Path.GetFullPath(path));
            }

            return (opened.Count(path => string.Equals(path, Path.GetFullPath(app), StringComparison.OrdinalIgnoreCase)), opened.Count(path => string.Equals(path, Path.GetFullPath(lib), StringComparison.OrdinalIgnoreCase)));
        }

        public override Stream OpenRead(string path)
        {
            _opened.Enqueue(path);
            return base.OpenRead(path);
        }
    }
}
