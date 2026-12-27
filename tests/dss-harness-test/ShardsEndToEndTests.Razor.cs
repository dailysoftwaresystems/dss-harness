using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>The rows of a real project with Razor files (<see cref="ARazorProjectsChange_RunsTheClassesBoundToIt"/>).</summary>
public sealed partial class ShardsEndToEndTests
{
    private const string Cart = """
        <h1 title="cart">Cart</h1>
        <Badge Count="@Items.Count" />

        @code {
            public List<int> Items { get; } = [];

            public void AddItem() => Items.Add(1);
        }

        """;

    /// <summary>The tests of the Razor project: of a component by what it does, of the one it holds, and of neither.</summary>
    private const string RazorTests = """
        using Xunit;

        namespace Shop.Tests;

        public class CartTests
        {
            [Fact] public void Adds()
            {
                var cart = new Cart();
                cart.AddItem();
                Assert.NotEmpty(cart.Items);
            }
        }

        public class BadgeTests { [Fact] public void Counts() => Assert.Equal(0, new Badge().Count); }

        public class NamesTests { [Fact] public void Names() => Assert.NotEmpty("Cart.razor AddItem"); }

        """;

    /// <summary>
    /// A real project of the Razor SDK, built and tested by <c>dotnet test</c> on VSTest: a change of a component's markup
    /// alone runs its class and that of the component that holds it, and no other, one whose text names them among them.
    /// Each kind of change of a Razor file is <see cref="RazorAffectedTests"/>'; this is of the build, the listing and the
    /// run. Its packages are this machine's (<see cref="DotnetRepositoryAsync"/>).
    /// </summary>
    [Fact]
    public async Task ARazorProjectsChange_RunsTheClassesBoundToIt()
    {
        using var temp = new TempDirectory();
        using var clock = new ClockWatch();

        await DotnetRepositoryAsync(temp, testingPlatform: false, extension: false, (seeded, _) => seeded);

        var project = File.ReadAllText(temp.Combine("Second", "Second.csproj"));
        var razor = project
            .Replace("Sdk=\"Microsoft.NET.Sdk\"", "Sdk=\"Microsoft.NET.Sdk.Razor\"", StringComparison.Ordinal)
            .Replace("  <ItemGroup>\n", "  <ItemGroup>\n    <FrameworkReference Include=\"Microsoft.AspNetCore.App\" />\n", StringComparison.Ordinal);

        Assert.Equal(2, razor.Split("Razor", StringSplitOptions.None).Length);
        Assert.Contains("FrameworkReference", razor, StringComparison.Ordinal);

        temp.WriteFile("Second/Second.csproj", razor.Replace("<NuGetAudit>", "<RootNamespace>Shop</RootNamespace>\n    <ImplicitUsings>enable</ImplicitUsings>\n    <NuGetAudit>", StringComparison.Ordinal));
        temp.WriteFile("Second/_Imports.razor", "@using Microsoft.AspNetCore.Components\n");
        temp.WriteFile("Second/Cart.razor", Cart);
        temp.WriteFile("Second/Badge.razor", "<b>@Count</b>\n\n@code { [Parameter] public int Count { get; set; } }\n");
        temp.WriteFile("Second/RazorTests.cs", RazorTests);
        await new HarnessFactory().CommitAllAsync(temp.Path, "a project with Razor files", TestContext.Current.CancellationToken);

        try
        {
            temp.WriteFile("Second/Badge.razor", "<i>@Count</i>\n\n@code { [Parameter] public int Count { get; set; } }\n");
            await BuildAsync(temp);

            Assert.Equal(["Shop.Tests.BadgeTests.Counts", "Shop.Tests.CartTests.Adds"], (await TestedAsync(temp, HarnessExit.Success, "*.trx", "--affected", "HEAD")).Reported);
        }
        catch (Exception ex) when (clock.Explains(ex))
        {
            Assert.Skip($"Its builds did not run on an honest clock - {clock.Seen}: {ex.Message}");
        }
    }
}
