using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// The repository map's ranking: a declaration's centrality is how many files other than its own and a test's hold a
/// reference that binds to it, raised by how its name matches the task as find weighs a name's words - whole words,
/// never a piece of one, so a task's small words raise nothing - and no declaration of a test's file is ranked; a size of
/// 0 gives no map at all. The map is pages, none of its lines dropped, and a kept map's count is read from its first page.
/// </summary>
public sealed class CodebaseRepositoryMapTests
{
    /// <summary>The fixture: a few declarations, one used within its own file and from one other, and a test's file.</summary>
    private static readonly (string Path, string Text)[] Files =
    [
        ("src/Total.cs", "public class Total\n{\n    public int Sum() => 1;\n}\n"),
        ("src/Theater.cs", "public class Theater\n{\n}\n"),
        ("src/Totalizer.cs", "public class Totalizer\n{\n}\n"),
        ("src/Hub.cs", "public class Hub\n{\n    public static int Count() => 1;\n\n    public int Twice() => Count() + Count();\n}\n"),
        ("src/User.cs", "public class User\n{\n    public int Use() => Hub.Count();\n}\n"),
        ("tests/TotalTests.cs", "public class TotalTests\n{\n    [Fact]\n    public void ATotalThatIsSummed_IsTheTotalOfTheShapes() => new Total().Sum();\n}\n\npublic class Shapes\n{\n}\n"),
    ];

    /// <summary>
    /// A declaration's centrality counts the files other than its own whose references bind to it - a use inside its own
    /// file, and a test's, count for nothing.
    /// </summary>
    [Fact]
    public async Task ADeclarationsCentrality_CountsOtherFilesOnly_NeverItsOwnNorATests()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);

        Assert.Equal((1, 0.0), view.CentralityOf(Card(view, "Count").Id, string.Empty));
        Assert.Equal((0, 0.0), view.CentralityOf(Card(view, "Sum").Id, string.Empty));
    }

    /// <summary>
    /// A task raises a declaration whose name holds its words whole - a name holding all of them by its whole share - and
    /// none whose name only holds them as pieces of longer words, nor any for the task's small words, which no name holds.
    /// </summary>
    [Fact]
    public async Task ATaskRaisesANameThatHoldsItsWordsWhole_NeverOneThatHoldsThemAsPieces()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);

        Assert.Equal((0, 1.0), view.CentralityOf(Card(view, "Total").Id, "total"));
        Assert.Equal((0, 0.0), view.CentralityOf(Card(view, "Theater").Id, "fix the total, a total to the end"));
        Assert.Equal((0, 0.0), view.CentralityOf(Card(view, "Totalizer").Id, "fix the total, a total to the end"));

        // The two whose names hold the task whole lead, before the one other files use; neither piece-holder is raised.
        var central = view.Central("total");

        Assert.Equal(["Sum", "Total"], central.Take(2).Select(card => card.Name).Order(StringComparer.Ordinal));
        Assert.Equal("Count", central[2].Name);
    }

    /// <summary>The declarations are ranked with no card of any made, for a card walks its node's callers and callees. Red where one is made for a node ranked, or for one that binds to it.</summary>
    [Fact]
    public async Task TheRankingOfTheDeclarations_MakesNoCard()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);

        var ranked = view.CentralIds("total");

        Assert.Equal(0, view.CardsMade);
        Assert.Equal(view.Central("total").Select(card => card.Id), ranked);
    }

    /// <summary>
    /// No declaration of a file that declares a test is ranked: the test, its class and what stands beside it. Every other is,
    /// the tree's project at its root (<see cref="CodebaseGraphTree.RepositoryProject"/>) and each property it declares among them.
    /// </summary>
    [Fact]
    public async Task NoDeclarationOfATestsFile_IsRanked()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);

        Assert.Equal(["ATotalThatIsSummed_IsTheTotalOfTheShapes", "Shapes", "TotalTests"], view.OutlineFile("tests/TotalTests.cs")!.Select(card => card.Name).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["Count", "Hub", "ImplicitUsings", "Nullable", CodebaseGraphTree.RepositoryProject, "Sum", "TargetFramework", "Theater", "Total", "Totalizer", "Twice", "Use", "User"],
            view.Central("the total of the shapes").Select(card => card.Name).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// A file is test code by the tests the link finds in it, never by a class its reader only marks as one that may be a test by
    /// a base another file declares: a production <c>testclient.py</c> - a name unittest's <c>test*.py</c> collects - whose class is
    /// built on an imported base that is no <c>TestCase</c> is ranked, and a <c>tests.py</c> whose class the link finds built on a
    /// <c>TestCase</c> subclass another module declares is not, nor is that module, which declares a test class itself.
    /// </summary>
    [Fact]
    public async Task AFileIsTestCode_ByTheTestsTheLinkFinds_NeverByAClassOnlyMarkedAsOneThatMayBe()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]).Resolving();
        tree.Write("pkg/base.py", "class BaseClient:\n    def get(self):\n        return 1\n");
        tree.Write("pkg/testclient.py", "from .base import BaseClient\n\n\nclass TestClient(BaseClient):\n    def test_mode(self):\n        return 2\n");
        tree.Write("pkg/cases.py", "import unittest\n\n\nclass ShopCase(unittest.TestCase):\n    pass\n");
        tree.Write("pkg/tests.py", "from .cases import ShopCase\n\n\nclass CartTests(ShopCase):\n    def test_total(self):\n        return 3\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var view = await QueriesAsync(tree);

        // Both classes of the files unittest collects by their names may be tests by their bases; the link finds CartTests one.
        Assert.Equal(
            [("pkg/base.py", "BaseClient"), ("pkg/base.py", "get"), ("pkg/testclient.py", "TestClient"), ("pkg/testclient.py", "test_mode")],
            view.Central(string.Empty)
                .Where(card => card.Kind is CodeNodeKinds.Type or CodeNodeKinds.Member)
                .Select(card => (card.Path, card.Name))
                .OrderBy(card => card.Path, StringComparer.Ordinal)
                .ThenBy(card => card.Name, StringComparer.Ordinal));
    }

    /// <summary>A size of 0 gives no map: no pages at all, not even a header, and its meta says so.</summary>
    [Fact]
    public async Task ASizeOfNothing_GivesNoMap()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);

        var (pages, meta) = CodebaseRepositoryMap.Make(view, "total", 0);

        Assert.Empty(pages);
        Assert.Equal((0, 0), (meta["declarations"]!.GetValue<int>(), meta["tokens"]!.GetValue<int>()));
        Assert.StartsWith("at commit ", CodebaseRepositoryMap.Make(view, "total", 100).Pages[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// The map is pages, and no line of it is dropped: page 1 holds its header and the whole lines whose joined text fits
    /// its tokens, then its last line - which page of how many, and where the rest is - and the pages after it hold the
    /// rest, the same size each, every line on one page, once. Red with the map cut at its size, the lines past it
    /// dropped.
    /// </summary>
    [Fact]
    public async Task TheMap_IsPages_PageOneTheWholeLinesThatFitItsTokens_ThenItsLastLine()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);
        var whole = CodebaseRepositoryMap.Make(view, "the total of the shapes", 2_000);
        var lines = string.Join('\n', whole.Pages).Split('\n').ToList();

        // The map this test pages: small enough to cut, ranked as the task ranks it, with its header first as always.
        var (pages, meta) = CodebaseRepositoryMap.Make(view, "the total of the shapes", 80);
        var kept = new List<string>();

        foreach (var line in lines)
        {
            kept.Add(line);

            if (EstimatedTokens.Of(string.Join('\n', kept)) > 80 && kept.Count > 1)
            {
                kept.RemoveAt(kept.Count - 1);
                break;
            }
        }

        Assert.True(pages.Count > 1, string.Join('\n', pages));
        Assert.Equal(string.Join('\n', kept)

            // The last line, in the one wording a map of a ground of reads has: it serves steps with the tool and
            // steps without it alike, so it says where the rest is, not how this step asks for it.
            + "\nmap page 1 of " + pages.Count.ToString(System.Globalization.CultureInfo.InvariantCulture)
            + " · the rest is on the pages after it, which a step whose graph is tools asks the graph for",
            pages[0]);
        Assert.All(pages.Skip(1), page => Assert.StartsWith("repository map page ", page, StringComparison.Ordinal));
        Assert.EndsWith(
            "map page " + pages.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " of " + pages.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) + " · the last",
            pages[^1],
            StringComparison.Ordinal);

        // Every line of the map is on one page, once: page 1 under its header and its last line, each page after it
        // under its first line and its last.
        var given = new List<string>(pages[0].Split('\n')[..^1]);

        foreach (var page in pages.Skip(1))
        {
            given.AddRange(page.Split('\n')[1..^1]);
        }

        Assert.Equal(lines, given);
    }

    /// <summary>A map that fits its page is one page: its lines with nothing added, no last line, and its count one.</summary>
    [Fact]
    public async Task AMapThatFitsItsPage_IsOnePage_WithNoLastLine()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);

        var (pages, _) = CodebaseRepositoryMap.Make(view, "total", 2_000);

        Assert.Single(pages);
        Assert.StartsWith("at commit ", pages[0], StringComparison.Ordinal);
        Assert.DoesNotContain("map page ", pages[0], StringComparison.Ordinal);
        Assert.Equal(1, CodebaseRepositoryMap.PagesOf(pages[0]));
    }

    /// <summary>
    /// A kept map's count is read from its first page's own last line, the line every step of its ground is told: the
    /// pages the map was made in, where it goes on; one where it does not; and one where the page's last line is anything
    /// but, word for word, the line the map gives a first page - another page's, or a line that only begins as one does.
    /// </summary>
    [Fact]
    public async Task AKeptMapsCount_IsReadFromItsFirstPagesOwnLastLine()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);
        var (pages, _) = CodebaseRepositoryMap.Make(view, "the total of the shapes", 80);
        var head = pages[0][..pages[0].LastIndexOf('\n')];

        Assert.True(pages.Count > 1, string.Join('\n', pages));
        Assert.Equal(pages.Count, CodebaseRepositoryMap.PagesOf(pages[0]));
        Assert.Equal(1, CodebaseRepositoryMap.PagesOf(head));
        Assert.Equal(1, CodebaseRepositoryMap.PagesOf(pages[^1]));
        Assert.Equal(1, CodebaseRepositoryMap.PagesOf(head + "\nmap page 1 of 3 · the last"));
        Assert.Equal(1, CodebaseRepositoryMap.PagesOf(head + "\nmap page 1 of 03 · the rest is on the pages after it, which a step whose graph is tools asks the graph for"));
        Assert.Equal(1, CodebaseRepositoryMap.PagesOf(head + "\nmap page 1 of 3 · the rest is on the pages after it, which a step whose graph is tools asks the graph for, and more"));
        Assert.Equal(1, CodebaseRepositoryMap.PagesOf(string.Empty));
    }

    /// <summary>
    /// Two makes of the same map give the same bytes, page for page: every step of a ground of reads is given the same
    /// first page, the prefix a client caches, and the pages after it the same for whoever asks.
    /// </summary>
    [Fact]
    public async Task TwoMakes_OfTheSameView_GiveTheSamePages()
    {
        using var tree = await TreeAsync();
        var view = await QueriesAsync(tree);

        var (pages, meta) = CodebaseRepositoryMap.Make(view, "the total of the shapes", 80);
        var again = CodebaseRepositoryMap.Make(view, "the total of the shapes", 80);

        Assert.Equal(pages, again.Pages);
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(meta, again.Meta), again.Meta.ToJsonString());
    }

    /// <summary>The card of the declaration <paramref name="symbol"/> resolves to.</summary>
    private static GraphCard Card(CodebaseGraphQueries view, string symbol)
        => Assert.IsType<GraphResolve.Found>(view.Resolve(symbol)).Card;

    /// <summary>The tree of <see cref="Files"/> as a repository holds them, its C# files compiled by its project (<see cref="CodebaseGraphTree.RepositoryAsync"/>).</summary>
    private static Task<CodebaseGraphTree> TreeAsync() => CodebaseGraphTree.RepositoryAsync(Files);

    private static async Task<CodebaseGraphQueries> QueriesAsync(CodebaseGraphTree tree) => new((await tree.CheckAsync(null, null)).Read);
}
