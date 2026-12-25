using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
using DssHarness.Core.Repository;

namespace DssHarness.Tests;

/// <summary>What a sync binds again as a Razor file, or C# it names, moves; and a version of a tree's Razor files bound without a disk that holds it.</summary>
public sealed partial class CSharpResolverKeysTests
{
    private const string Counter = "<p>@Count</p>\n@code {\n    [Parameter] public int Count { get; set; }\n}\n";
    private const string Page = "<Counter Count=\"3\" />\n";

    /// <summary>
    /// An edit of a component's markup binds that file alone; one of its members binds each file that names it too; and a
    /// component taken away, or come, binds the page whose tag it is, whose own text is as it was: what the build's generator
    /// writes of the page is another.
    /// </summary>
    [Fact]
    public async Task AnEditOfARazorFile_BindsItAndEachFileItMoves()
    {
        using var temp = new TempDirectory();
        using var tree = RazorTree(temp);
        await tree.BindAsync();
        Assert.Equal(["csharp:/App/App.Counter"], Named(tree, "Counter"));

        Assert.Equal(["App/Counter.razor"], Bound(await SyncAsync(tree, () => tree.Edit("App/Counter.razor", Counter.Replace("<p>", "<p>of ", StringComparison.Ordinal)), "App/Counter.razor")));

        var renamed = await SyncAsync(tree, () => tree.Edit("App/Counter.razor", Counter.Replace("Count", "Total", StringComparison.Ordinal)), "App/Counter.razor");
        Assert.Contains("App/Page.razor", Bound(renamed));
        Assert.DoesNotContain("App/Alone.razor", Bound(renamed));
        Assert.Empty(Named(tree, "Count"));

        await SyncAsync(tree, () => tree.Remove("App/Counter.razor"), "App/Counter.razor");
        Assert.Empty(Named(tree, "Counter"));

        await SyncAsync(tree, () => tree.Edit("App/Counter.razor", Counter), "App/Counter.razor");
        Assert.Equal(["csharp:/App/App.Counter"], Named(tree, "Counter"));
        Assert.Equal(["csharp:/App/App.Counter.Count"], Named(tree, "Count"));
    }

    /// <summary>A using put in an <c>_Imports.razor</c> binds a page's tag to the component it brings, and one taken out lets it go.</summary>
    [Fact]
    public async Task AnEditOfTheImports_BindsWhatItReaches()
    {
        using var temp = new TempDirectory();
        using var tree = RazorTree(temp);
        tree.Edit("App/Page.razor", "<Box />\n");
        tree.Edit("App/Kept/Box.razor", "<p>box</p>\n");
        tree.Edit("App/_Imports.razor", "@using System.Text\n");
        await tree.BindAsync();
        Assert.Empty(Named(tree, "Box"));

        await SyncAsync(tree, () => tree.Edit("App/_Imports.razor", "@using App.Kept\n"), "App/_Imports.razor");
        Assert.Equal(["csharp:/App/App.Kept.Box"], Named(tree, "Box"));

        await SyncAsync(tree, () => tree.Edit("App/_Imports.razor", "@using System.Text\n"), "App/_Imports.razor");
        Assert.Empty(Named(tree, "Box"));
    }

    /// <summary>
    /// A version of the tree that holds a component the tree has none of - as a change that takes one away is compared with what
    /// stood before - binds it, and the page whose tag it is, which the tree binds to nothing, to it: named as it was, each file
    /// where it stands in the tree. Of a tree that may hold agents' work the generators run inside the isolation, over copies in
    /// a folder its children read, and nothing is left of the run there or where they write.
    /// </summary>
    [Fact]
    public async Task AVersionWithAComponentTheTreeHasNoneOf_BindsThePageToIt()
    {
        using var temp = new TempDirectory();
        using var tree = RazorTree(temp);
        tree.Remove("App/Counter.razor");
        await tree.BindAsync();

        var layout = new HarnessLayout(temp.Path, temp.Path);
        var mechanism = new PassThroughMechanism();
        using var toolchains = new HarnessFactory().GraphToolchains(CSharpTrees.Files, TestIsolation.Under(mechanism));
        var request = new CodebaseGraphSync(layout, CodebaseGraphTree.RecordLess(layout, "run"), CodebaseGraphShape.Default, "worktrees", false, "test") { AgentsWork = new GraphAgentsWork(new HarnessConfig(), layout) };
        var asked = tree.Build.Started.Count;
        IReadOnlyDictionary<string, FileExtract> version;
        string temporary, written;

        using (var held = (await toolchains.OfAsync(request.AgentsWork, request.Run, request.Tree, temp.Combine("held"), [], TestContext.Current.CancellationToken))!.Enter())
        {
            temporary = GraphToolchain.AskedIn(CSharpTrees.Files);
            written = GraphToolchain.WrittenIn(CSharpTrees.Files).Path;
            version = await tree.VersionAsync(("App/Counter.razor", Counter));
        }

        var run = Assert.Single(tree.Build.Started.Skip(asked));
        Assert.Same(mechanism, run.Isolation?.Mechanism);
        Assert.Contains(run.Arguments, argument => argument.Contains(Path.Combine(temporary, "dssharness-version-"), StringComparison.Ordinal));
        Assert.StartsWith(temp.Path, temporary, StringComparison.Ordinal);

        Assert.Equal(["csharp:/App/App.Counter", "csharp:/App/App.Counter.Count"], version["App/Counter.razor"].Nodes.Where(node => node.Kind != CodeNodeKinds.Namespace).Select(node => node.Id.Whole()));
        Assert.Equal(["csharp:/App/App.Counter"], version["App/Page.razor"].References.Where(reference => reference.Name == "Counter").SelectMany(reference => reference.Targets!));
        Assert.DoesNotContain("App/Alone.razor", version.Keys);
        Assert.Empty(Directory.EnumerateFileSystemEntries(temporary));
        Assert.Empty(Directory.EnumerateFileSystemEntries(written));

        var units = (await tree.UnitsOfAsync("App/Counter.razor", "App/Deep/Box.razor"));
        Assert.Equal(("App", "App.Deep.Box"), (units("App/Deep/Box.razor").Names.Single(), units("App/Deep/Box.razor").Type));
        Assert.Equal("App.Page", units("App/Page.razor").Type);
    }

    /// <summary>
    /// A version of a Razor file whose path holds what an analyzer configuration's section reads as a pattern's is written by the
    /// generator as any other's, its class named as the tree's build names it.
    /// </summary>
    [Fact]
    public async Task AVersionOfAFileWhosePathReadsAsAPattern_IsBound()
    {
        const string Path = "App/{Kept}, [1]/Report{0}!.razor";
        using var temp = new TempDirectory();
        using var tree = RazorTree(temp);
        tree.Edit(Path, Counter);
        await tree.BindAsync();
        var held = tree.HeldOf(Path)!;
        Assert.DoesNotContain(held.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unbound);

        var version = (await tree.VersionAsync((Path, Counter.Replace("<p>", "<p>of ", StringComparison.Ordinal))))[Path];
        Assert.DoesNotContain(version.Dynamic, mark => mark.Kind == CodeGraphResolverMarks.Unbound);
        Assert.Equal(held.Nodes.Select(node => node.Id), version.Nodes.Select(node => node.Id));
    }

    private static Tree RazorTree(TempDirectory temp)
    {
        var tree = new Tree(temp, []);
        tree.Put("App/App.csproj", new MsbuildProject { Razor = true }.Text);
        tree.Edit("App/Counter.razor", Counter);
        tree.Edit("App/Page.razor", Page);
        tree.Edit("App/Alone.razor", "<p>alone</p>\n");
        return tree;
    }

    private static async Task<IReadOnlyDictionary<string, CodeGraphBoundFile>> SyncAsync(Tree tree, Action change, params string[] changed)
    {
        change();
        return await tree.BindAsync(changed.ToHashSet(StringComparer.Ordinal));
    }

    private static IReadOnlyList<string> Bound(IReadOnlyDictionary<string, CodeGraphBoundFile> bound) => [.. bound.Keys.Order(StringComparer.Ordinal)];

    /// <summary>What the page names by <paramref name="name"/>, as the graph holds it now.</summary>
    private static IReadOnlyList<string> Named(Tree tree, string name)
        => [.. tree.HeldOf("App/Page.razor")!.References.Where(reference => reference.Name == name).SelectMany(reference => reference.Targets!).Distinct(StringComparer.Ordinal)];
}
