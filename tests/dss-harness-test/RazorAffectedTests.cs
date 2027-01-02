using DssHarness.Core.Codebase;
using DssHarness.Core.Codebase.Languages;
using DssHarness.Core.Testing.Affected;

namespace DssHarness.Tests;

/// <summary>
/// The tests a change of a Razor file chooses, by a checkout's own graph: those bound to what the change is in, by what the
/// build's compiler bound - a test that makes the component, one that renders it by its type as bUnit's do, one of a
/// component that holds it, one of the C# it uses - and no other's, whatever names it.
/// </summary>
public sealed class RazorAffectedTests
{
    private const string Cart = """
        <h1 title="cart">Cart</h1>
        <Badge Count="@Items.Count" />
        <button @onclick="AddItem">Add</button>

        @code {
            public List<int> Items { get; } = [];

            public void AddItem() => Items.Add(Prices.Of(1));

            public void Clear() => Items.Clear();
        }
        """;

    private static readonly (string Path, string Text)[] Shop =
    [
        ("src/_Imports.razor", "@using Shop.Widgets\n@namespace Shop\n@attribute [System.ComponentModel.Description(\"shop\")]\n"),
        ("src/Cart.razor", Cart),
        ("src/Widgets/Badge.razor", "<b>@Count</b>\n@code { [Parameter] public int Count { get; set; } }\n"),
        ("src/Prices.cs", "namespace Shop;\n\npublic static class Prices\n{\n    public static int Of(int cents) => cents;\n}\n"),
        ("other/Alone.razor", "<p>Cart Badge AddItem</p>\n"),
        ("tests/ShopTests.cs", """
            using Microsoft.AspNetCore.Components;
            using Shop;
            using Shop.Widgets;
            using Xunit;

            public class ShopTests
            {
                [Fact] public void Adds() => new Cart().AddItem();

                [Fact] public void Clears() => new Cart().Clear();

                [Fact] public void Renders() => Render<Cart>();

                [Fact] public void Counts() => Render<Badge>();

                [Fact] public void Prices() => Shop.Prices.Of(2);

                [Fact] public void Nothing() => Render<Repository.other.Alone>();

                private static void Render<TComponent>() where TComponent : IComponent, new() => _ = new TComponent();
            }
            """),
    ];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>
    /// A member of the <c>@code</c> block changed chooses each test that reaches it - the one that calls it, and each that
    /// makes or renders the component whose markup names it - and one no markup names, the tests that call it alone; the
    /// markup alone changed, each test of the component and none of what it holds; what a component holds changed, its own
    /// tests and those of the component that holds it; an <c>_Imports.razor</c>'s attribute, those of each component below its
    /// folder, its using, those of each whose names it leads elsewhere, and of none where it leads none; and
    /// C# a component calls, the component's as C#'s.
    /// </summary>
    [Theory]
    [InlineData("src/Cart.razor", "Prices.Of(1)", "Prices.Of(2)", "Adds, Clears, Renders")]
    [InlineData("src/Cart.razor", "Items.Clear()", "Items.RemoveAll(_ => true)", "Clears")]
    [InlineData("src/Cart.razor", "title=\"cart\"", "title=\"basket\"", "Adds, Clears, Renders")]
    [InlineData("src/Widgets/Badge.razor", "<b>@Count</b>", "<i>@Count</i>", "Adds, Clears, Counts, Renders")]
    [InlineData("src/_Imports.razor", "@using Shop.Widgets", "@using System.Text\n@using Shop.Widgets", "")]
    [InlineData("src/_Imports.razor", "@using Shop.Widgets", "@using System.Text", "Adds, Clears, Renders")]
    [InlineData("src/_Imports.razor", "Description(\"shop\")", "Description(\"store\")", "Adds, Clears, Counts, Renders")]
    [InlineData("src/Prices.cs", "=> cents;", "=> cents + 1;", "Adds, Clears, Prices, Renders")]
    [InlineData("other/Alone.razor", "AddItem", "AddItem Prices", "Nothing")]
    public async Task AChangeOfARazorFile_ChoosesTheTestsBoundToWhatItIsIn(string path, string was, string now, string tests)
    {
        using var tree = await ShopAsync();
        var text = Shop.Single(file => file.Path == path).Text;
        Assert.Contains(was, text, StringComparison.Ordinal);
        tree.Write(path, text.Replace(was, now, StringComparison.Ordinal));

        Assert.Equal(tests, await ReachedAsync(tree));
    }

    /// <summary>
    /// A field put into a struct a component's code declares chooses the tests of each struct of it that holds one, at any remove, which name the changed one nowhere: a value held lies where it is
    /// declared, there as in a C# file. A class that has one as a field is a reference to its holders, so none of them lies by it.
    /// </summary>
    [Fact]
    public async Task AFieldPutIntoAComponentsStruct_ChoosesTheTestsOfWhatHoldsIt()
    {
        const string Grid = "<p>1</p>\n@code {\n    public struct Point { public int X; }\n\n    public struct Line { public Point From; }\n\n    public struct Path { public Line First; }\n\n    public class Pen { public Point At; }\n\n    public struct Held { public Pen By; }\n}\n";
        using var tree = await CodebaseGraphTree.RepositoryAsync(
        [
            ("src/Grid.razor", Grid),
            ("tests/GridTests.cs", "using System.Runtime.CompilerServices;\nusing Repository.src;\nusing Xunit;\n\npublic class GridTests\n{\n    [Fact] public void Paths() => Assert.True(Unsafe.SizeOf<Grid.Path>() > 0);\n\n    [Fact] public void Holds() => Assert.True(Unsafe.SizeOf<Grid.Held>() > 0);\n}\n"),
        ]);
        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        tree.Write("src/Grid.razor", Grid.Replace("public int X; }", "public int X; public int Y; }", StringComparison.Ordinal));

        Assert.Equal("Paths", await ReachedAsync(tree));
    }

    /// <summary>A component taken out chooses each test of the component whose tag named it, which names nothing now, and none of one it was no part of.</summary>
    [Fact]
    public async Task AComponentTakenOut_ChoosesTheTestsOfWhatHeldIt()
    {
        using var tree = await ShopAsync();
        File.Delete(Path.Combine(tree.Tree, "src", "Widgets", "Badge.razor"));
        tree.Write("src/_Imports.razor", "@namespace Shop\n@attribute [System.ComponentModel.Description(\"shop\")]\n");
        var tests = Shop.Single(file => file.Path == "tests/ShopTests.cs").Text;
        tree.Write("tests/ShopTests.cs", tests.Replace("using Shop.Widgets;\n", string.Empty, StringComparison.Ordinal).Replace("Render<Badge>()", "Render<Repository.other.Alone>()", StringComparison.Ordinal));

        Assert.Equal("Adds, Clears, Counts, Renders", await ReachedAsync(tree));
    }

    private const string Whole = "namespace Shop;\n\npublic static class Prices\n{\n    public static int Of(int cents) => cents;\n}\n";
    private const string Broken = "namespace Shop;\n\npublic static class Prices\n{\n    public static int Of(int cents) => ;\n}\n";

    /// <summary>
    /// Where the generators of a project's build fail, or stop at an error of its C# before the Razor one writes, nothing says
    /// what its Razor files name: a change of any file of the project chooses every test of what is built on it, said once with
    /// what the compiler said, and none of a project beside it - whichever side of the change they failed on.
    /// </summary>
    [Theory]
    [InlineData(null, Whole, Changed, false, "its compiler failed")]
    [InlineData("warning CS8785: Generator 'RazorSourceGenerator' failed to generate source.", Whole, Changed, false, "CS8785")]
    [InlineData("", Whole, Broken, false, "its compiler stopped before them")]
    [InlineData("", Broken, Whole, true, "its compiler stopped before them")]
    public async Task AProjectWhoseRazorWasNotWritten_ChoosesEveryTestBuiltOnIt_OnEitherSide(string? said, string was, string now, bool before, string why)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("src/Shop.csproj", new MsbuildProject { Razor = true });
        tree.Write("src/Cart.razor", "<p>@Prices.Of(1)</p>\n");
        tree.Write("src/Prices.cs", was);
        tree.Project("tests/Shop.Tests.csproj", CodebaseGraphTree.RepositoryBuild with { References = ["../src/Shop.csproj"] });
        tree.Write("tests/ShopTests.cs", "using Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void Carts() => _ = new Shop.Cart();\n\n    [Fact] public void Others() { }\n}\n");
        tree.Project("beside/Beside.Tests.csproj", CodebaseGraphTree.RepositoryBuild);
        tree.Write("beside/BesideTests.cs", "using Xunit;\n\npublic class BesideTests\n{\n    [Fact] public void Beside() { }\n}\n");

        if (said is not { Length: 0 })
        {
            tree.Msbuild.Fail(Path.Combine(tree.Tree, "src", "Shop.csproj"), MsbuildStep.Generators, said ?? "it was killed");
        }

        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        tree.Write("src/Prices.cs", now);
        var answer = await AskedAsync(tree);

        Assert.Equal("Carts, Others", string.Join(", ", answer.Tests.Select(reach => reach.Test.Name).Order(StringComparer.Ordinal)));
        var lack = Assert.Single(answer.Lacking);
        Assert.Equal(("razor in 'src/Shop.csproj'" + (before ? " on a side of the change" : string.Empty), "src/Shop.csproj, tests/Shop.Tests.csproj"), (lack.Of, string.Join(", ", lack.Projects)));
        Assert.StartsWith(CSharpResolver.NoneWritten, lack.Why, StringComparison.Ordinal);
        Assert.Contains(why, lack.Why, StringComparison.Ordinal);
        Assert.DoesNotContain("dssharness-version-", lack.Why, StringComparison.Ordinal);
        Assert.Single(answer.Doubts, doubt => doubt.Kind == GraphAffectedDoubts.Lacking);
    }

    /// <summary>
    /// Where a run of a project's generators ended having written the C# of one Razor file and not of another - the compiler killed,
    /// or a file it could not write - the one not written is lacking, never bound to nothing alone: a change of it chooses every test of
    /// what is built on the project, and what was written is not taken for all there is.
    /// </summary>
    [Theory]
    [InlineData("it was killed", "its compiler failed")]
    [InlineData("error CS0016: Could not write to output file 'Badge_razor.g.cs' -- 'There is not enough space on the disk.'", "its compiler could not write all it made")]
    [InlineData("error CS2012: Cannot open 'Badge_razor.g.cs' for writing -- 'Access is denied.'", "its compiler could not write all it made")]
    public async Task ARazorFileAFailedRunWroteNothingOf_IsLacking_WhateverElseItWrote(string said, string why)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("src/Shop.csproj", new MsbuildProject { Razor = true });
        tree.Write("src/Cart.razor", "<p>1</p>\n");
        tree.Write("src/Badge.razor", "<b>1</b>\n");
        tree.Project("tests/Shop.Tests.csproj", CodebaseGraphTree.RepositoryBuild with { References = ["../src/Shop.csproj"] });
        tree.Write("tests/ShopTests.cs", "using Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void Carts() => _ = new Shop.Cart();\n\n    [Fact] public void Others() { }\n}\n");
        tree.Msbuild.FailWriting(Path.Combine(tree.Tree, "src", "Shop.csproj"), "Badge_razor.g.cs", said);

        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        tree.Write("src/Badge.razor", "<b>2</b>\n");
        var answer = await AskedAsync(tree);

        Assert.Equal("Carts, Others", string.Join(", ", answer.Tests.Select(reach => reach.Test.Name).Order(StringComparer.Ordinal)));
        var lack = Assert.Single(answer.Lacking);
        Assert.Equal("razor in 'src/Shop.csproj'", lack.Of);
        Assert.Contains(why, lack.Why, StringComparison.Ordinal);
    }

    /// <summary>
    /// A file two projects compile is lacking for each whose build says nothing of it, whichever comes first and whether or not the other's
    /// binds it: a change of it chooses every test of each such project - of a Razor file where the generators of both fail, or of one alone, and of
    /// a C# file where one project does not compile. Where neither lacks, its text as it was is bound, and no test that does not reach it is chosen.
    /// </summary>
    [Theory]
    [InlineData("Cart.razor", "A, B", "A, B")]
    [InlineData("Cart.razor", "B", "B")]
    [InlineData("Cart.cs", "B", "B")]
    [InlineData("Cart.cs", "", "")]
    public async Task AFileTwoProjectsCompile_IsLackingForEachThatLacks(string name, string lacking, string whole)
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        var razor = CSharpRazor.Is(name);
        tree.Write($"shared/{name}", razor ? "<p>1</p>\n" : "namespace Shared;\n\npublic class Cart\n{\n    public int Total() => 1;\n}\n");

        foreach (var project in new[] { "A", "B" })
        {
            var lacks = lacking.Contains(project, StringComparison.Ordinal);
            tree.Project($"{project}/{project}.csproj", new MsbuildProject { Razor = razor, Content = razor ? ["../shared/Cart.razor"] : [], Included = razor ? [] : lacks ? ["../shared/Cart.cs", "Gone.cs"] : ["../shared/Cart.cs"] });
            tree.Write($"{project}/Own.cs", $"namespace {project};\n\npublic class Own;\n");
            tree.Project($"{project}.Tests/{project}.Tests.csproj", CodebaseGraphTree.RepositoryBuild with { References = [$"../{project}/{project}.csproj"] });
            tree.Write($"{project}.Tests/{project}Tests.cs", $"using Xunit;\n\npublic class {project}Tests\n{{\n    [Fact] public void {project}Alone() => Assert.NotNull(new {project}.Own());\n}}\n");

            if (razor && lacks)
            {
                tree.Msbuild.Fail(Path.Combine(tree.Tree, project, $"{project}.csproj"), MsbuildStep.Generators, "it was killed");
            }
        }

        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        tree.Write($"shared/{name}", razor ? "<p>2</p>\n" : "namespace Shared;\n\npublic class Cart\n{\n    public int Total() => 2;\n}\n");
        var answer = await AskedAsync(tree);

        var expected = whole.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(project => $"{(razor ? "razor" : "csharp")} in '{project}/{project}.csproj'").ToList();
        Assert.True(expected.SequenceEqual(answer.Lacking.Select(lack => lack.Of).Order(StringComparer.Ordinal)), string.Join("\n", answer.Lacking.Select(lack => $"{lack.Of}: {lack.Why}")));
        Assert.Equal(string.Join(", ", whole.Split(", ", StringSplitOptions.RemoveEmptyEntries).Select(project => $"{project}Alone")), string.Join(", ", answer.Tests.Select(reach => reach.Test.Name).Order(StringComparer.Ordinal)));
    }

    /// <summary>
    /// Where the generators of one of a project's builds fail and another's write every file, the project is lacking all the same: what a
    /// file names in the failed build alone nothing says, though the file is bound by the other.
    /// </summary>
    [Fact]
    public async Task AFrameworkWhoseGeneratorsFail_LeavesItsProjectLacking_ThoughAnotherBindsItsFiles()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Project("src/Shop.csproj", new MsbuildProject { Razor = true, Frameworks = ["net9.0", "net10.0"] });
        tree.Write("src/Cart.razor", "<p>1</p>\n");
        tree.Write("src/Own.cs", "namespace Shop;\n\npublic class Own;\n");
        tree.Project("tests/Shop.Tests.csproj", CodebaseGraphTree.RepositoryBuild with { References = ["../src/Shop.csproj"] });
        tree.Write("tests/ShopTests.cs", "using Xunit;\n\npublic class ShopTests\n{\n    [Fact] public void Alone() => Assert.NotNull(new Shop.Own());\n}\n");
        tree.Msbuild.FailWriting(Path.Combine(tree.Tree, "src", "Shop.csproj"), "Cart_razor.g.cs", "it was killed", "net10.0");

        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        tree.Write("src/Cart.razor", "<p>2</p>\n");
        var answer = await AskedAsync(tree);

        Assert.Equal("razor in 'src/Shop.csproj'", Assert.Single(answer.Lacking).Of);
        Assert.Equal("Alone", Assert.Single(answer.Tests).Test.Name);
    }

    private const string Changed = "namespace Shop;\n\npublic static class Prices\n{\n    public static int Of(int cents) => cents + 1;\n}\n";

    private static async Task<CodebaseGraphTree> ShopAsync()
    {
        var tree = await CodebaseGraphTree.RepositoryAsync(Shop);
        var initialised = await tree.Harness.InitService.InitializeAsync(tree.Tree, Token);
        Assert.True(initialised.Succeeded, initialised.Message);
        await tree.CommitAsync();
        return tree;
    }

    /// <summary>The tests the tree's uncommitted changes choose, by their own names, in order.</summary>
    private static async Task<string> ReachedAsync(CodebaseGraphTree tree)
        => string.Join(", ", (await AskedAsync(tree)).Tests.Select(reach => reach.Test.Name).Order(StringComparer.Ordinal));

    /// <summary>What the tree's uncommitted changes choose.</summary>
    private static async Task<AffectedAnswer> AskedAsync(CodebaseGraphTree tree)
        => (await new CheckoutAffected(tree.Harness.ContextLoader, tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.FilePermissions, tree.Harness.Platform, tree.Harness.Output)
            .AskAsync(tree.Tree, new AffectedSince("HEAD"), programs: false, Token)).Ask.Answer;
}
