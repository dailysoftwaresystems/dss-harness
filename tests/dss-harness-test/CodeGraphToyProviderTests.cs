using DssHarness.Core.Codebase;

namespace DssHarness.Tests;

/// <summary>
/// A second language's provider, the toy one (<see cref="ToyExtractor"/>, <see cref="ToyResolver"/>), drives the rows of the
/// bound graph through the one contract every resolver binds by and the graph's service, as C#'s does, with a grammar and a
/// toolchain of its own (<see cref="ToyToolchain"/>): each of its projects installed before its files bind, a file of no
/// project or of one whose install failed bound by no build with why, a toolchain put right binding the tree again though no
/// file of it changed, and the tests a change of its members and of its anonymous functions reaches - nothing of it read as
/// C#'s.
/// </summary>
public sealed class CodeGraphToyProviderTests
{
    private const string Missing = "'left-pad' is not in the offline cache";

    /// <summary>A toy file no toy project holds is bound by no build, with why, and nothing it calls is linked; a project's files bind.</summary>
    [Fact]
    public async Task AToyFileNoProjectHolds_IsBoundByNoBuild_WithWhy_AndNothingOfItIsLinked()
    {
        using var tree = await ShopAsync();
        tree.Write("tools/loose.toy", "class Loose\ndef Go\ncall Shop.Total\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(["tools/loose.toy is bound by no build: no toy project holds it"], queries.UnreadOf(queries.Card("toy:Loose.Go")));
        Assert.Empty(queries.UnreadOf(queries.Card("toy:Shop.Total")));
        Assert.Equal(1, queries.Card("toy:Shop.Total").Callers);
        Assert.Equal(["src", "tests"], tree.ToyToolchain.Started.Select(request => Path.GetFileName(request.WorkingDirectory)));
    }

    /// <summary>
    /// Each toy project is installed by its toolchain before its files bind - from its folder, with its offline setting, once -
    /// and a sync that finds every project ready runs nothing.
    /// </summary>
    [Fact]
    public async Task EachToyProject_IsInstalledOnce_FromItsFolder_WithItsOfflineSetting_BeforeItsFilesBind()
    {
        using var tree = await ShopAsync();
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(2, tree.ToyToolchain.Started.Count);

        foreach (var ((folder, project), request) in new[] { ("src", "shop.toyproj"), ("tests", "tests.toyproj") }.Zip(tree.ToyToolchain.Started))
        {
            Assert.Equal(ToyToolchain.Program, request.FileName);
            Assert.Equal(["install", request.Arguments[1], "--offline"], request.Arguments);
            Assert.EndsWith(Path.Combine(folder, project), request.Arguments[1], StringComparison.Ordinal);
            Assert.Equal(Path.GetDirectoryName(request.Arguments[1]), request.WorkingDirectory);
            Assert.Equal("1", request.Environment["TOY_OFFLINE"]);
            Assert.True(File.Exists(Path.Combine(tree.Tree, folder, ToyToolchain.Lock)));
        }

        Assert.Empty(queries.UnreadOf(queries.Card("toy:Shop.Total")));
        Assert.Equal(1, queries.Card("toy:Shop.Total").Callers);

        await tree.SyncAsync();

        Assert.Equal(2, tree.ToyToolchain.Started.Count);
    }

    /// <summary>An install that fails is the why of each file of its project - what ran, where, and what it said - and nothing of them is linked.</summary>
    [Fact]
    public async Task AToyInstallThatFails_IsTheWhyOfEachFileOfItsProject_AndNothingOfThemIsLinked()
    {
        using var tree = await ShopAsync();
        tree.ToyToolchain.Failing = Missing;
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var shop = tree.ToyToolchain.Started[0];

        // What the environment this row runs in keeps from the install is said after it (ResolverPrepared.Ran), where it holds such a name.
        var why = $"src/shop.toy is bound by no build: 'toy install {shop.Arguments[1]} --offline' in '{shop.WorkingDirectory}' failed: error TOY01: {Missing}";
        var said = Assert.Single(queries.UnreadOf(queries.Card("toy:Shop.Total")));
        Assert.True(said == why || said.StartsWith($"{why} - it ran without the names this tool keeps from what it starts: ", StringComparison.Ordinal), said);
        Assert.Equal(0, queries.Card("toy:Shop.Total").Callers);
        Assert.False(File.Exists(Path.Combine(tree.Tree, "src", ToyToolchain.Lock)));
    }

    /// <summary>
    /// A toolchain put right binds the tree again though no file of it changed - its install run again and its files bound -
    /// a tree whose projects are ready asks nothing, and a project whose lock is gone is installed again.
    /// </summary>
    [Fact]
    public async Task AToolchainPutRight_BindsTheTreeAgain_ThoughNoFileOfItChanged()
    {
        using var tree = await ShopAsync();
        tree.ToyToolchain.Failing = Missing;
        await tree.CommitAsync();
        await tree.SyncAsync();

        tree.ToyToolchain.Failing = null;
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(4, tree.ToyToolchain.Started.Count);
        Assert.Empty(queries.UnreadOf(queries.Card("toy:Shop.Total")));
        Assert.Equal(1, queries.Card("toy:Shop.Total").Callers);

        await tree.SyncAsync();

        Assert.Equal(4, tree.ToyToolchain.Started.Count);

        File.Delete(Path.Combine(tree.Tree, "src", ToyToolchain.Lock));
        await tree.SyncAsync();

        Assert.Equal(5, tree.ToyToolchain.Started.Count);
        Assert.EndsWith(Path.Combine("src", "shop.toyproj"), tree.ToyToolchain.Started[^1].Arguments[1], StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(tree.Tree, "src", ToyToolchain.Lock)));
    }

    /// <summary>
    /// A change of a toy member reaches the tests that run it, and no other: by the calls its resolver binds, at any remove,
    /// and through the edges its toolchain says - what a call dispatches to is reached by a test that both makes the call and
    /// names the type that holds it, and never by one that only makes the call.
    /// </summary>
    [Fact]
    public async Task AChangeOfAToyMember_ReachesTheTestsThatRunIt_ThroughTheEdgesItsToolchainSays()
    {
        using var tree = await ShopAsync();
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(["toy:ShopTests.Totals"], Tests(queries, "src/shop.toy", "toy:Shop.Price"));
        Assert.Equal(["toy:ShopTests.Others"], Tests(queries, "src/shop.toy", "toy:Shop.Other"));
        Assert.Equal(["toy:ShopTests.Pays"], Tests(queries, "src/pay.toy", "toy:Card.Pay"));
    }

    /// <summary>A change of a toy anonymous function - one nothing names - reaches the tests of what makes it, and no other.</summary>
    [Fact]
    public async Task AChangeOfAToyAnonymousFunction_ReachesTheTestsOfWhatMakesIt()
    {
        using var tree = await ShopAsync();
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);

        Assert.Equal(CodeSubKinds.Delegate, queries.Card("toy:Shop.Total.<fn1>").SubKind);
        Assert.Equal(["toy:ShopTests.Totals"], Tests(queries, "src/shop.toy", "toy:Shop.Total.<fn1>"));
    }

    /// <summary>
    /// A toy function named as a value a call is given, and an anonymous one made there, belong to the member whose code writes
    /// them, as C#'s do: a change of either reaches each test that runs that member, whatever the call does with it.
    /// </summary>
    [Fact]
    public async Task AToyFunctionGivenAsAValue_ReachesTheTestsOfTheMemberThatWritesIt()
    {
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new ToyResolver([]));
        tree.Write("src/help.toy", "class Help\ndef Take\ndef Alpha\ndef Named\ncall Help.Take Help.Alpha\ndef Made\ncall Help.Take fn\n");
        tree.Write("tests/help_tests.toy", "class HelpTests\ntest Names\ncall Help.Named\ntest Makes\ncall Help.Made\ntest Takes\ncall Help.Take\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await CodebaseGraphToolTests.QueriesAsync(tree);
        var help = queries.ExtractOf("src/help.toy")!;

        Assert.True(help.Bound);
        Assert.Equal([("toy:Help.Made.<fn1>", "toy:Help.Made", true)], help.Nodes.Where(node => node.SubKind == CodeSubKinds.Delegate).Select(node => (node.Id.Whole(), node.Parent!.Whole(), node.Anonymous)));
        Assert.Equal(["toy:HelpTests.Names"], Tests(queries, "src/help.toy", "toy:Help.Alpha"));
        Assert.Equal(["toy:HelpTests.Makes"], Tests(queries, "src/help.toy", "toy:Help.Made.<fn1>"));
        Assert.Empty(Affected(queries, "src/help.toy", "toy:Help.Alpha").Doubts);
    }

    /// <summary>
    /// A tree of the toy language bound by a resolver that installs its projects: a shop whose total makes an anonymous
    /// function, a payment its toolchain says dispatches to a card's, and the tests of each - one that asks for a payment
    /// without a card - in two projects.
    /// </summary>
    private static async Task<CodebaseGraphTree> ShopAsync()
    {
        var tree = await CodebaseGraphTree.CreateAsync();
        tree.Resolving(new ToyResolver([new ExtractEdge("toy:IPay.Pay", "toy:Card.Pay", CodeEdgeKinds.Dispatches, 2)], installs: true));
        tree.ToyProject("src/shop.toyproj");
        tree.ToyProject("tests/tests.toyproj");
        tree.Write("src/shop.toy", "class Shop\ndef Total\ncall Shop.Price\nfn\ndef Price\ndef Other\n");
        tree.Write("src/pay.toy", "class IPay\ndef Pay\nclass Card\ndef Pay\n");
        tree.Write("tests/shop_tests.toy", "class ShopTests\ntest Totals\ncall Shop.Total\ntest Others\ncall Shop.Other\ntest Pays\ncall Card\ncall IPay.Pay\ntest Asks\ncall IPay.Pay\n");
        return tree;
    }

    /// <summary>What a change of <paramref name="id"/> in <paramref name="path"/> affects, as the view <paramref name="queries"/> reads says.</summary>
    internal static CodebaseAffected Affected(CodebaseGraphQueries queries, string path, string id)
    {
        IReadOnlyList<GraphAffecting> changes = [new GraphAffecting(path) { Id = id }];
        return CodebaseAffected.Of(queries, changes, [CodebaseAffected.Before(queries, queries, changes)]);
    }

    /// <summary>The tests a change of <paramref name="id"/> in <paramref name="path"/> reaches, by id, in order.</summary>
    private static IReadOnlyList<string> Tests(CodebaseGraphQueries queries, string path, string id) => AffectedTree.Named(Affected(queries, path, id).Tests);
}
