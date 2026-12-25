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
    {
        var asked = await new CheckoutAffected(tree.Harness.ContextLoader, tree.Service, tree.Harness.GitClient, tree.Harness.FileSystem, tree.Harness.FilePermissions, tree.Harness.Platform, tree.Harness.Output)
            .AskAsync(tree.Tree, new AffectedSince("HEAD"), programs: false, Token);
        return string.Join(", ", asked.Ask.Answer.Tests.Select(reach => reach.Test.Name).Order(StringComparer.Ordinal));
    }
}
