using System.Text;
using DssHarness.Core.Codebase;
using DssHarness.Core.Results;

namespace DssHarness.Tests;

/// <summary>The context pack (value 370) and change-first (value 371): <see cref="CodebaseContextPack"/> over a synced view.</summary>
public sealed class CodebaseContextPackTests
{
    private readonly CancellationToken _token = TestContext.Current.CancellationToken;

    /// <summary>
    /// A pack whose work ended before a page of it was asked is told apart from one that holds none, and is not made: whoever asks
    /// as a newer message takes its place goes on to that one's. Red where the asking raises.
    /// </summary>
    [Fact]
    public void APackEndedBeforeAPageWasAsked_IsNotMade_AndSaysSo()
    {
        var ended = new ContextPackAsked(() => throw new InvalidOperationException("made once its work had ended"));

        ended.End();

        Assert.False(ended.TryPages(out var pages));
        Assert.Null(pages);
    }

    /// <summary>A page size a whole small pack fits on: the most a step's graphPromptTokens says.</summary>
    private const int Wide = 20_000;

    /// <summary>The names of the C# shop's tasks.</summary>
    public static TheoryData<string> ShopTasks => [.. ContextPackFixtures.CSharpTasks.Select(task => task.Name)];

    /// <summary>
    /// Measurement 1 over the C# repository: each task's page 1 holds the declarations its reference answer needs, at the
    /// count stored, and under a tight size goes on to a page after it; under change-first the changed nodes lead, then
    /// their tests.
    /// </summary>
    [Theory]
    [MemberData(nameof(ShopTasks))]
    public async Task EachShopTask_IsPackedWithTheDeclarationsItsAnswerNeeds_AtTheCountStored(string name)
    {
        var task = ContextPackFixtures.CSharpTasks.Single(one => one.Name == name);
        using var tree = await ShopAsync();
        var (queries, changes) = await ChangedAsync(tree, task.Change);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest(task.Text, All) { From = task.Change is null ? ContextPackFrom.Task : ContextPackFrom.Changes, Changes = changes });

        var tight = CodebaseContextPack.Make(queries, new ContextPackRequest(task.Text, All) { From = task.Change is null ? ContextPackFrom.Task : ContextPackFrom.Changes, Changes = changes, Tokens = ContextPackFixtures.TightTokens });

        var held = task.Needed.Where(qualified => pack.Nodes.Any(id => queries.Card(id).Qualified == qualified)).ToList();
        Assert.True(held.Count == task.Held, $"{task.Name} holds {held.Count} of [{string.Join(", ", task.Needed)}], stored {task.Held}:\n{pack.Text}");
        Assert.True(pack.Tokens <= CodebaseContextPack.DefaultTokens, pack.Text);
        var heldTight = task.Needed.Count(qualified => tight.Nodes.Any(id => queries.Card(id).Qualified == qualified));
        Assert.True(heldTight == task.HeldTight && tight.More, $"{task.Name} holds {heldTight} on page 1 under {ContextPackFixtures.TightTokens} tokens, stored {task.HeldTight}, a page after it {(tight.More ? "following" : "none")}:\n{tight.Text}");

        if (task.Change is { } change)
        {
            var lines = pack.Text.Split('\n');
            Assert.Equal("changed:", lines[1]);
            Assert.Contains(change.Path, lines[2], StringComparison.Ordinal);
            Assert.Equal("their tests:", lines[3]);
            Assert.Contains(" | tests ", lines[4], StringComparison.Ordinal);
            Assert.Equal(task.Needed[0], queries.Card(pack.Nodes[0]).Qualified);
            Assert.Equal(task.Needed[1], queries.Card(pack.Nodes[1]).Qualified);
        }
    }

    [Fact]
    public async Task ThePack_IsTheSameEveryTime_FromOneViewAndOnePrompt()
    {
        using var tree = await ShopAsync();
        var request = new ContextPackRequest(ContextPackFixtures.CSharpTasks[1].Text, All) { Writes = Covered("src/Checkout/**") };

        var first = CodebaseContextPack.Make(await QueriesAsync(tree), request);
        var again = CodebaseContextPack.Make(await QueriesAsync(tree), request);

        Assert.Equal(first.Text, again.Text);
        Assert.Equal(first.Nodes, again.Nodes);
        Assert.Equal(first.Tokens, EstimatedTokens.Of(first.Text));
        Assert.Equal(first.Text.Split('\n')[1..^1], first.Lines.Select(line => line.Text));
        Assert.Equal(first.Nodes, first.Lines.Select(line => line.Id).Distinct());
    }

    [Fact]
    public async Task ANodeSeededTwice_IsRecordedByItsHeaviestSeed_TheOneItsLineSays()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var total = Id(queries, "Shop.Orders.Order.Total");
        var declared = queries.OutlineFile("src/Orders/Order.cs")!.Count(card => CodeNodeKinds.Declarations.Contains(card.Kind));

        var edited = CodebaseContextPack.Make(queries, new ContextPackRequest("`Order.Total`", All) { Worked = [new(total, Edited: true)] });
        var filed = CodebaseContextPack.Make(queries, new ContextPackRequest("`src/Orders/Order.cs` and `Order.Total`", All));

        Assert.EndsWith(" | edited before", Line(edited, queries, "Shop.Orders.Order.Total"), StringComparison.Ordinal);
        Assert.Equal("edited before", Assert.Single(edited.Seeds, seed => seed.Id == total).Why);
        Assert.Matches("; packed from the task: 1 working set node\\(s\\), [0-9]+ node\\(s\\) its words match$", edited.Text.Split('\n')[0]);
        Assert.EndsWith(" | named", Line(filed, queries, "Shop.Orders.Order.Total"), StringComparison.Ordinal);
        Assert.Equal("named", Assert.Single(filed.Seeds, seed => seed.Id == total).Why);
        Assert.Contains($"; packed from the task: 1 node(s) it names, {declared - 1} declaration(s) of the files it names, ", filed.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Equal(filed.Seeds.Count, filed.Seeds.Select(seed => seed.Id).Distinct().Count());
    }

    /// <summary>
    /// The classes of the work item a step goes on with seed its pack (<see cref="ContextPackRequest.Closure"/>):
    /// every site's and the home's declaration is a seed of the weight of a named symbol - so a fresh agent's pack
    /// holds every site's declaration, not only those near the defect - a site whose symbol its file does not carry,
    /// or that names none, seeding the file's declarations as a file the prompt names, and a site whose file the view
    /// does not hold seeding nothing. The first line says the sites and homes among what the pack was seeded from.
    /// </summary>
    [Fact]
    public async Task EverySiteAndHomeOfTheItemsClasses_SeedsThePackAtTheWeightOfANamedSymbol()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var store = queries.OutlineFile("src/Storage/MemoryOrderStore.cs")!.Count(card => CodeNodeKinds.Declarations.Contains(card.Kind));
        var receipts = queries.OutlineFile("src/Checkout/Receipt.cs")!.Count(card => CodeNodeKinds.Declarations.Contains(card.Kind));

        var pack = CodebaseContextPack.Make(
            queries,
            new ContextPackRequest("Close the class of the checkout's reference.", All)
            {
                Closure =
                [
                    new ContextPackClosure("src/Checkout/CheckoutService.cs", "Checkout", Home: true),
                    new ContextPackClosure("src/Storage/MemoryOrderStore.cs", "Save", Home: false),
                    new ContextPackClosure("src/Storage/MemoryOrderStore.cs", "NotThere", Home: false),
                    new ContextPackClosure("src/Checkout/Receipt.cs", null, Home: false),
                    new ContextPackClosure("src/Nope.cs", "Whatever", Home: false),
                ],
            });

        // Every site's declaration and the home's, each named by why it is a seed.
        Assert.EndsWith(" | the home of a class the item closes", Line(pack, queries, "Shop.Checkout.CheckoutService.Checkout"), StringComparison.Ordinal);
        Assert.EndsWith(" | a site of a class the item closes", Line(pack, queries, "Shop.Storage.MemoryOrderStore.Save"), StringComparison.Ordinal);
        Assert.EndsWith(" | in a file a class of the item names", Line(pack, queries, "Shop.Storage.MemoryOrderStore.Find"), StringComparison.Ordinal);
        Assert.EndsWith(" | in a file a class of the item names", Line(pack, queries, "Shop.Checkout.Receipt"), StringComparison.Ordinal);

        Assert.Equal("the home of a class the item closes", Assert.Single(pack.Seeds, seed => seed.Id == Id(queries, "Shop.Checkout.CheckoutService.Checkout")).Why);
        Assert.Equal("a site of a class the item closes", Assert.Single(pack.Seeds, seed => seed.Id == Id(queries, "Shop.Storage.MemoryOrderStore.Save")).Why);

        // The declarations the home and the sites seeded, with the fallbacks their symbols leave, counted as declarations
        // among the first line's seeds; the file the view does not hold seeds nothing.
        Assert.True(pack.Text.Split('\n')[0].Contains($"; packed from the task: {1 + store + receipts} declaration(s) at the sites and homes of the classes it is to close", StringComparison.Ordinal), $"store={store}, receipts={receipts}; first line: {pack.Text.Split('\n')[0]}");
    }

    /// <summary>
    /// A class's site is read by the pack's own rules of what a prompt names, as the plan check reads it: a path written
    /// with backslashes or a leading <c>./</c> is the path the view holds, and a symbol written with its parameters names
    /// the symbol, as one written with its language's own separators does - so a site the plan check accepts seeds its
    /// declaration at the weight of a named symbol, never its file alone or nothing.
    /// </summary>
    [Fact]
    public async Task ASitesPathAndSymbol_AreReadAsAPromptsNamesAre_SoASiteThePlanCheckAcceptsSeedsItsDeclaration()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(
            queries,
            new ContextPackRequest("Close the class of the checkout's reference.", All)
            {
                Closure =
                [
                    new ContextPackClosure("./src/Checkout/CheckoutService.cs", "Checkout(Order order)", Home: true),
                    new ContextPackClosure("src\\Storage\\MemoryOrderStore.cs", " Save ", Home: false),
                ],
            });

        Assert.EndsWith(" | the home of a class the item closes", Line(pack, queries, "Shop.Checkout.CheckoutService.Checkout"), StringComparison.Ordinal);
        Assert.EndsWith(" | a site of a class the item closes", Line(pack, queries, "Shop.Storage.MemoryOrderStore.Save"), StringComparison.Ordinal);
        Assert.Equal(
            ["a site of a class the item closes", "the home of a class the item closes"],
            pack.Seeds.Where(seed => seed.Why.EndsWith("a class the item closes", StringComparison.Ordinal)).Select(seed => seed.Why).Order(StringComparer.Ordinal));
        Assert.Contains("; packed from the task: 2 declaration(s) at the sites and homes of the classes it is to close", pack.Text.Split('\n')[0], StringComparison.Ordinal);

        var parted = CodebaseContextPack.Make(
            queries,
            new ContextPackRequest("Close the class.", All) { Closure = [new ContextPackClosure("src/Storage/MemoryOrderStore.cs", "MemoryOrderStore::Save", Home: false)] });

        Assert.Equal([Id(queries, "Shop.Storage.MemoryOrderStore.Save")], parted.Seeds.Where(seed => seed.Why == "a site of a class the item closes").Select(seed => seed.Id));
    }

    /// <summary>
    /// The sites of one file seed from what the file declares, read once however many sites name it: five sites of one file
    /// make the cards one makes. Red where the file's declarations are read again for each site.
    /// </summary>
    [Fact]
    public async Task TheSitesOfOneFile_SeedFromItsDeclarationsReadOnce()
    {
        using var tree = await ShopAsync();

        async Task<long> CardsMadeFor(int sites)
        {
            var queries = await QueriesAsync(tree);
            var before = queries.CardsMade;

            CodebaseContextPack.Make(
                queries,
                new ContextPackRequest("Close the class.", All) { Closure = [.. Enumerable.Repeat(new ContextPackClosure("src/Storage/MemoryOrderStore.cs", "Save", Home: false), sites)] });

            return queries.CardsMade - before;
        }

        Assert.Equal(await CardsMadeFor(1), await CardsMadeFor(5));
    }

    /// <summary>
    /// A site naming a key by its last quoted place seeds that key, as a site naming a declaration with some of its scopes
    /// does: a path's quoted name is one place, read by the name it quotes, where the pack matched a declaration's name only
    /// where a dot stood before it - and the key fell back to its file alone.
    /// </summary>
    [Fact]
    public async Task ASiteNamingAKeyByItsLastQuotedPlace_SeedsThatKey()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(DottedAppSettings);
        var queries = await QueriesAsync(tree);
        var key = Id(queries, "json:config/appsettings.json#Logging.LogLevel[\"Microsoft.AspNetCore\"]");

        var pack = CodebaseContextPack.Make(
            queries,
            new ContextPackRequest("Close the class.", All) { Closure = [new ContextPackClosure("config/appsettings.json", "[\"Microsoft.AspNetCore\"]", Home: false)] });

        Assert.Equal("a site of a class the item closes", Assert.Single(pack.Seeds, seed => seed.Id == key).Why);
    }

    /// <summary>
    /// A site written in single quotes seeds what the double quotes seed, with the place alone and with its whole path: the
    /// pack reads a site's symbol as the writer writes a path.
    /// </summary>
    [Fact]
    public async Task ASiteNamingAKeyInSingleQuotes_SeedsThatKey()
    {
        using var tree = await CodebaseGraphToolTests.TreeAsync(DottedAppSettings);
        var queries = await QueriesAsync(tree);
        var key = Id(queries, "json:config/appsettings.json#Logging.LogLevel[\"Microsoft.AspNetCore\"]");

        foreach (var symbol in new[] { "['Microsoft.AspNetCore']", "Logging.LogLevel['Microsoft.AspNetCore']" })
        {
            var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Close the class.", All) { Closure = [new ContextPackClosure("config/appsettings.json", symbol, Home: false)] });

            Assert.Equal("a site of a class the item closes", Assert.Single(pack.Seeds, seed => seed.Id == key).Why);
        }
    }

    /// <summary>An appsettings file whose logging levels name one key with a dot of its own beside keys nested by the same dots.</summary>
    private static readonly (string Path, string Text) DottedAppSettings =
        ("config/appsettings.json", "{\n  \"Logging\": {\n    \"LogLevel\": {\n      \"Microsoft.AspNetCore\": \"Warning\",\n      \"Microsoft\": {\n        \"AspNetCore\": \"Error\"\n      }\n    }\n  }\n}\n");

    [Fact]
    public async Task TheSeeds_AreWhatThePromptNamesExactly_InBackquotesOrAsAQualifiedNameAHandleOrAPathAndLine()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var handle = queries.Card(Id(queries, "Shop.Storage.MemoryOrderStore.All")).Handle;
        var prompt = $"""
            Look at `SalesReport.Sales`, at `src/Orders/OrderLine.cs`, at `src/Checkout/Receipt.cs:4` and at Shop.Pricing.ICustomerHistory.HasOrdered.
            The last answer named {handle}.
            src/Storage/IOrderStore.cs(8,9): error CS0001: something
               at Shop.Tests.OrderTests.Total_AddsEveryLine() in C:\agent\_work\1\s\tests\Shop.Tests\OrderTests.cs:line 10
            """;

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest(prompt, All) { Tokens = Wide });

        Assert.EndsWith(" | named", Line(pack, queries, "Shop.Reports.SalesReport.Sales"), StringComparison.Ordinal);
        Assert.EndsWith(" | in a file named", Line(pack, queries, "Shop.Orders.OrderLine.Amount"), StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(pack, queries, "Shop.Checkout.Receipt"), StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(pack, queries, "Shop.Pricing.ICustomerHistory.HasOrdered"), StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(pack, queries, "Shop.Storage.MemoryOrderStore.All"), StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(pack, queries, "Shop.Storage.IOrderStore.Find"), StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(pack, queries, "Shop.Tests.OrderTests.Total_AddsEveryLine"), StringComparison.Ordinal);
        Assert.StartsWith("codebase graph: view 'base' at ", pack.Text, StringComparison.Ordinal);
        // OrderLine is a positional record: its file declares the type, its Amount, and the three properties and the Deconstruct
        // the compiler makes of its parameters - six declarations, as the compiler binds them.
        Assert.Contains("; packed from the task: 6 node(s) it names, 6 declaration(s) of the files it names, ", pack.Text.Split('\n')[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task APathFromAnotherPlace_NamesTheFileTheViewHolds_ByItsLongestEndingHeld_OrTheOneFileEndingWithIt()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);

        var foreign = CodebaseContextPack.Make(queries, new ContextPackRequest("it threw at C:\\agent\\_work\\1\\s\\src\\Orders\\Order.cs:line 34", All));
        var under = CodebaseContextPack.Make(queries, new ContextPackRequest($"it threw at {Path.Combine(tree.Tree, "src", "Orders", "Order.cs")}:34", All));
        var project = CodebaseContextPack.Make(queries, new ContextPackRequest("Shop.Tests\\OrderTests.cs(10,5): error CS0001: something", All));
        var parameters = CodebaseContextPack.Make(queries, new ContextPackRequest("see `PriceCalculator.Price(Order order)`", All));

        Assert.EndsWith(" | named", Line(foreign, queries, "Shop.Orders.Order.Total"), StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(under, queries, "Shop.Orders.Order.Total"), StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(project, queries, "Shop.Tests.OrderTests.Total_AddsEveryLine"), StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(parameters, queries, "Shop.Pricing.PriceCalculator.Price"), StringComparison.Ordinal);
    }

    /// <summary>Every node the prompt's words match seeds the pack, however many, but those the step may not read: counted, never named.</summary>
    [Fact]
    public async Task TheWordMatches_AreEveryOneTheStepMayRead()
    {
        using var tree = await TreeAsync(
            ("secret/Gadget.cs", "public class Gadget\n{\n}\n"),
            ("src/Gadgets.cs", string.Concat(Enumerable.Range(1, 12).Select(at => $"public class Gadget{(char)('A' + at - 1)}\n{{\n}}\n\n"))));
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Gadget", path => !path.StartsWith("secret/", StringComparison.Ordinal)));

        Assert.EndsWith("; packed from the task: 12 node(s) its words match", pack.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Equal(12, pack.Seeds.Count(seed => seed.Why == "matches the task"));
        Assert.DoesNotContain("secret/", pack.Text, StringComparison.Ordinal);
        Assert.True(pack.Refused > 0);
    }

    /// <summary>
    /// Whether a file may be read is asked once a file while a pack or a map is made, however many nodes and edges lead to it:
    /// each ask follows the file's links on the disk. Red with a node's or an edge's own ask (CodebaseContextPack.OncePerFile).
    /// </summary>
    [Fact]
    public async Task WhetherAFileMayBeRead_IsAskedOnceAFile_OfAPackAndOfAMap()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var asked = new List<string>();

        bool MayRead(string path)
        {
            asked.Add(path);
            return true;
        }

        Assert.NotEmpty(CodebaseContextPack.Make(queries, new ContextPackRequest("Order", MayRead)).Nodes);
        Assert.NotEmpty(asked);
        Assert.Equal(asked.Distinct(StringComparer.Ordinal), asked);

        asked.Clear();
        Assert.NotEmpty(CodebaseRepositoryMap.Make(queries, "Order", 2_000, MayRead).Pages);
        Assert.NotEmpty(asked);
        Assert.Equal(asked.Distinct(StringComparer.Ordinal), asked);
    }

    /// <summary>
    /// The nodes a prompt's words match are the pack's seeds in the order their cards were weighed in: a declaration of
    /// generated code after every other however well its name matches, a summary's word and a path's each a little of a
    /// name's, a type spread over files by the part that speaks for it, and equals by id - though no card is made of any.
    /// </summary>
    [Fact]
    public async Task TheWordMatches_AreInTheOrderTheirCardsAreRankedIn()
    {
        using var tree = await TreeAsync(
            ("src/Made.g.cs", "public class ParcelWeightLabel\n{\n}\n\npublic partial class ParcelWeight\n{\n}\n"),
            ("src/Boxes.cs", "public class WeightB\n{\n}\n\npublic class WeightA\n{\n}\n\n/// <summary>The label of a parcel.</summary>\npublic class WeightC\n{\n}\n"),
            ("src/Label.cs", "public class WeightD\n{\n}\n"),
            ("src/Spread.cs", "public partial class ParcelWeight\n{\n    public void Turn()\n    {\n    }\n}\n"),
            ("src/Told.cs", "/// <summary>Its weight.</summary>\npublic class Told\n{\n}\n"));
        var queries = await QueriesAsync(tree);
        var before = queries.CardsMade;

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("parcel weight label", All) { Tokens = 0 });

        Assert.Equal(0, queries.CardsMade - before);
        Assert.Equal(["Turn", "WeightC", "WeightD", "WeightA", "WeightB", "Told", "ParcelWeightLabel", "ParcelWeight"], pack.Seeds.Select(seed => queries.Card(seed.Id).Name));
        Assert.All(pack.Seeds, seed => Assert.Equal("matches the task", seed.Why));
    }

    /// <summary>
    /// A pack's page 1 makes the cards of its own lines alone, however many nodes its prompt matches, and a later page is laid
    /// when it is asked: all of them in turn hold every match, each once, the best first. Red with the pack laid whole as it
    /// is made, and with a card of each match.
    /// </summary>
    [Fact]
    public async Task APage_MakesTheCardsOfItsOwnLinesAlone_AndEveryPageInTurnGivesEveryMatch()
    {
        async Task<(long First, long All)> CardsMadeOf(int matches)
        {
            using var tree = await CodebaseGraphTree.CreateAsync();
            tree.Write("src/gadgets.toy", string.Concat(Enumerable.Range(1000, matches).Select(at => $"class Gadget{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n")));
            await tree.CommitAsync();
            await tree.SyncAsync();
            var queries = await QueriesAsync(tree);
            var before = queries.CardsMade;

            var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Gadget", All) { Tokens = 600 });
            var first = queries.CardsMade - before;
            var nodes = Pages(pack).SelectMany(page => page.Nodes).ToList();

            Assert.Equal(pack.Seeds.Select(seed => seed.Id).Order(StringComparer.Ordinal), nodes.Order(StringComparer.Ordinal));
            Assert.Equal(matches, nodes.Count);
            return (first, queries.CardsMade - before);
        }

        var few = await CardsMadeOf(200);
        var many = await CardsMadeOf(800);

        Assert.Equal(few.First, many.First);
        Assert.True(many.All > many.First, $"{many}");
    }

    /// <summary>
    /// The pages of one pack are of one graph: page 2, asked once a file it lists was edited, one taken out and the graph synced
    /// again, is what it would have been before, as the step's first message was - and a pack made after is of what the tree
    /// holds now. Red where a later page is walked on the graph as it stands when it is asked.
    /// </summary>
    [Fact]
    public async Task APageAskedAfterAnEditAndASync_IsOfTheGraphThePackWasMadeOf()
    {
        static string Gadgets(string name) => string.Concat(Enumerable.Range(100, 60).Select(at => $"class {name}{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n"));

        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Write("src/a.toy", Gadgets("GadgetA"));
        tree.Write("src/b.toy", Gadgets("GadgetB"));
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await QueriesAsync(tree);
        var request = new ContextPackRequest("Gadget", All) { Tokens = 300 };
        var untouched = Pages(CodebaseContextPack.Make(queries, request)).Select(page => page.Text).ToList();

        var pack = CodebaseContextPack.Make(queries, request);

        tree.Write("src/a.toy", "class First\nclass Second\n" + Gadgets("GadgetC"));
        File.Delete(Path.Combine(tree.Tree, "src", "b.toy"));
        await tree.CommitAsync();
        await tree.SyncAsync();

        Assert.True(untouched.Count > 2, $"{untouched.Count}");
        Assert.Equal(untouched, Pages(pack).Select(page => page.Text));

        var after = Pages(CodebaseContextPack.Make(await QueriesAsync(tree), request)).SelectMany(page => page.Nodes).ToList();

        Assert.Equal(60, after.Count);
        Assert.All(after, id => Assert.Contains("GadgetC", id, StringComparison.Ordinal));
    }

    /// <summary>
    /// A page that could not be laid is told as that each time it is asked, and so is every page after it - never as the end of
    /// the text -, and the pages before stay. Red where the lines are taken to be at their end.
    /// </summary>
    [Fact]
    public void AFailureOfALaterPage_IsRaisedOfThatPageAndOfEachAfter_NeverSaidAsTheTextsEnd()
    {
        static IEnumerable<GraphTextLine> Lines()
        {
            for (var at = 0; at < 40; at++)
            {
                yield return new GraphTextLine(null, $"line {at.ToString(System.Globalization.CultureInfo.InvariantCulture)} of a text");
            }

            throw new IOException("the disk said no");
        }

        var text = GraphTextPages.AsAsked(Lines(), 100, page => $"page {page.ToString(System.Globalization.CultureInfo.InvariantCulture)}", _ => null);

        Assert.False(text.Page(1)!.Last);
        Assert.Equal("the disk said no", Assert.Throws<IOException>(() => text.Page(50)).Message);
        Assert.Equal("the disk said no", Assert.Throws<IOException>(() => text.Page(50)).Message);
        Assert.NotNull(text.Page(1));
    }

    /// <summary>
    /// A stop of the call that asks for a page is that call's alone: it is stopped, and whoever asks after is told that the
    /// laying ended - as one who asks once the pages' laying was ended is -, never stopped itself, and never told that the
    /// text ends there. Red with the stop kept as it came.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void APageAfterAStop_OrAfterTheLayingsEnd_IsToldAsNoLongerToBeHad(bool stopped)
    {
        IEnumerable<GraphTextLine> Lines()
        {
            for (var at = 0; at < 40 || !stopped; at++)
            {
                yield return new GraphTextLine(null, $"line {at.ToString(System.Globalization.CultureInfo.InvariantCulture)} of a text");
            }

            throw new OperationCanceledException(new CancellationToken(canceled: true));
        }

        var text = GraphTextPages.AsAsked(Lines(), 100, page => $"page {page.ToString(System.Globalization.CultureInfo.InvariantCulture)}", _ => null);

        Assert.False(text.Page(1)!.Last);

        if (stopped)
        {
            Assert.Throws<OperationCanceledException>(() => text.Page(50));
        }
        else
        {
            text.End();
        }

        Assert.StartsWith("the text's later pages can no longer be laid: ", Assert.Throws<InvalidOperationException>(() => text.Page(50)).Message, StringComparison.Ordinal);
        Assert.NotNull(text.Page(1));
    }

    /// <summary>
    /// A hundred thousand nodes the prompt's words match each seed the pack, every one weighed by its score's share of the
    /// best match's: none is left out of the seeds for a count, and page 1 holds the best of them. Red with the ten best
    /// alone (WordSeeds).
    /// </summary>
    [Fact]
    public async Task AHundredThousandWordMatches_SeedThePack()
    {
        const int Matches = 100_000;
        using var tree = await CodebaseGraphTree.CreateAsync();
        tree.Write("src/gadgets.toy", string.Concat(Enumerable.Range(0, Matches).Select(at => $"class Gadget{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n")));
        await tree.CommitAsync();
        await tree.SyncAsync();
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Gadget", All));

        Assert.Equal(Matches, pack.Seeds.Count(seed => seed.Why == "matches the task"));
        Assert.EndsWith($"; packed from the task: {Matches} node(s) its words match", pack.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.NotEmpty(pack.Nodes);
        Assert.True(pack.More);
    }

    /// <summary>
    /// A name several nodes the step may read carry seeds every one of them, however many, the weight of a name written
    /// shared among them: of twelve, each the prompt's words match as well as the best weighs more as a word match than as a
    /// twelfth of the name, and says so - one the step may not read none of them, and counted left out; of two, a word
    /// match of each weighs more than its half.
    /// </summary>
    [Fact]
    public async Task ANameSeveralNodesCarry_SeedsEveryOneTheStepMayRead_SharingTheWeightOfAName()
    {
        var many = string.Concat(Enumerable.Range(1, 12).Select(at => $"public class G{at}\n{{\n    public void Go()\n    {{\n    }}\n}}\n\n"));
        using var crowded = await TreeAsync(("src/G.cs", many), ("secret/H.cs", "public class H\n{\n    public void Go()\n    {\n    }\n}\n"));
        var crowdedQueries = await QueriesAsync(crowded);

        var all = CodebaseContextPack.Make(crowdedQueries, new ContextPackRequest("see `Go`", path => !path.StartsWith("secret/", StringComparison.Ordinal)));

        Assert.Equal(
            [.. Enumerable.Range(1, 12).Select(at => $"csharp:/Repository/G{at}.Go()").Order(StringComparer.Ordinal)],
            all.Seeds.Select(seed => seed.Id).Where(id => id.EndsWith(".Go()", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
        Assert.Equal(
            [("matches the task", 12)],
            all.Seeds.Where(seed => seed.Id.EndsWith(".Go()", StringComparison.Ordinal)).GroupBy(seed => seed.Why).Select(why => (why.Key, why.Count())).OrderBy(why => why.Key, StringComparer.Ordinal));
        Assert.True(all.Refused > 0);

        using var tree = await TreeAsync(
            ("src/A.cs", "public class A\n{\n    public void Go()\n    {\n    }\n}\n"),
            ("src/B.cs", "public class B\n{\n    public void Go()\n    {\n    }\n}\n"));
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("see `Go`", All));

        Assert.Equal([("csharp:/Repository/A.Go()", "matches the task"), ("csharp:/Repository/B.Go()", "matches the task")], pack.Seeds.Select(seed => (seed.Id, seed.Why)));
    }

    /// <summary>The walk goes on from a seed named and from a word match alike, as far as the pages need: no count of hops ends it.</summary>
    [Fact]
    public async Task TheWalk_GoesOnFromEverySeed_WithNoCountOfHops()
    {
        using var tree = await TreeAsync(("src/Chain.cs", Chain));
        var queries = await QueriesAsync(tree);

        var named = CodebaseContextPack.Make(queries, new ContextPackRequest("`First`", All));
        var matched = CodebaseContextPack.Make(queries, new ContextPackRequest("first", All));

        Assert.EndsWith(" | named", Line(named, queries, "Chain.First"), StringComparison.Ordinal);
        Assert.Contains(" | called by First", Line(named, queries, "Chain.Second"), StringComparison.Ordinal);
        Assert.Contains(" | called by Second", Line(named, queries, "Chain.Third"), StringComparison.Ordinal);
        Assert.Contains(" | called by Third", Line(named, queries, "Chain.Fourth"), StringComparison.Ordinal);
        Assert.EndsWith(" | matches the task", Line(matched, queries, "Chain.First"), StringComparison.Ordinal);
        Assert.Contains(" | called by First", Line(matched, queries, "Chain.Second"), StringComparison.Ordinal);
        Assert.Contains(" | called by Third", Line(matched, queries, "Chain.Fourth"), StringComparison.Ordinal);
    }

    /// <summary>
    /// A node five hops from the seed is in the pack, on a page after the first where the first is full: the walk goes
    /// best first with no count of hops, and the pages go on as far as it does. Red with the hops a seed was walked
    /// (NamedHops, OtherHops), past which no page held it.
    /// </summary>
    [Fact]
    public async Task ANodeFiveHopsAway_IsOnALaterPackPage()
    {
        var chain = new StringBuilder("public static class Long\n{\n");

        for (var at = 0; at < 8; at++)
        {
            chain.Append(System.Globalization.CultureInfo.InvariantCulture, $"    public static void Step{at}()\n    {{\n        Step{at + 1}();\n    }}\n\n");
        }

        using var tree = await TreeAsync(("src/Long.cs", chain.Append("    public static void Step8()\n    {\n    }\n}\n").ToString()));
        var queries = await QueriesAsync(tree);
        var request = new ContextPackRequest("Review it.", All) { Worked = [new(Id(queries, "Long.Step0"), Edited: false)] };
        var first = CodebaseContextPack.Make(queries, request with { Tokens = 150 });

        var pages = Pages(first);
        var five = Id(queries, "Long.Step5");

        Assert.True(pages.Count > 1, first.Text);
        Assert.DoesNotContain(five, first.Nodes);
        var on = Assert.Single(pages, page => page.Lines.Any(line => line.Id == five));
        Assert.True(on.Page > 1);
        Assert.EndsWith(" | called by Step4", on.Lines.Single(line => line.Id == five).Text, StringComparison.Ordinal);
        Assert.Contains(pages.SelectMany(page => page.Lines), line => line.Id == Id(queries, "Long.Step8"));
    }

    /// <summary>
    /// Each node of the pack is scored by its seed's weight halved at each hop and by the confidence of the edge it is reached
    /// by, and generated code comes last whatever it scores: written by file, each file where its best node stands. Python's
    /// code, whose call of a member of a value of no known type is a doubt between every member of the name, gives the
    /// doubted edge - C#'s reader binds each call through the compiler's own model, and makes none.
    /// </summary>
    [Fact]
    public async Task EachNode_IsScoredByItsSeedsWeightHalvedAtEachHop_AndByTheEdgesConfidence_GeneratedCodeLast()
    {
        // From the seed, its four callees sharing what a call carries: near_go, the one declaration its import makes visible by
        // that name (unique), far_go through near_go (unique, a hop further), each run by a call on a value of no type its
        // reader can tell (doubted), made_go in a generated file (unique, but generated).
        using var tree = await CodebaseGraphTree.ByNamesAsync("python", 
            ("src/seed.py", "from src.near import near_go\nfrom src.made import made_go\n\n\ndef start(thing):\n    near_go()\n    made_go()\n    thing.run()\n"),
            ("src/near.py", "from src.far import far_go\n\n\ndef near_go():\n    far_go()\n"),
            ("src/far.py", "def far_go():\n    return 0\n"),
            ("src/loose.py", "class L1:\n    def run(self):\n        return 1\n\n\nclass L2:\n    def run(self):\n        return 2\n"),
            ("src/made.py", "# @generated\ndef made_go():\n    return 0\n"));
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("`start`", All));

        // Written by file, each file where its best node stands.
        var files = pack.Nodes.Select(id => queries.Card(id).Path).Distinct(StringComparer.Ordinal).ToList();
        Assert.Equal(["src/seed.py", "src/near.py", "src/far.py", "src/loose.py", "src/made.py"], files);
        Assert.EndsWith(" | called by start | unique", Line(pack, queries, "src.near.near_go"), StringComparison.Ordinal);
        Assert.EndsWith(" | called by near_go | unique", Line(pack, queries, "src.far.far_go"), StringComparison.Ordinal);
        Assert.EndsWith(" | called by start | doubted", Line(pack, queries, "src.loose.L1.run"), StringComparison.Ordinal);
        Assert.EndsWith(", generated | called by start | unique", Line(pack, queries, "src.made.made_go"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task ANodeTwoHopsFromAWorkedSeed_ScoresBelowAWordMatch_ForItsScoreIsHalvedAtEachHop()
    {
        // First is worked with (4): Second, one hop, scores 2; Third.Go, two hops, 1 - below Zebra, the best word match (2).
        using var tree = await TreeAsync(
            ("src/Chain.cs", "public static class Chain\n{\n    public static void First()\n    {\n        Second();\n    }\n\n    public static void Second()\n    {\n        Third.Go();\n    }\n}\n"),
            ("src/Third.cs", "public static class Third\n{\n    public static void Go()\n    {\n    }\n}\n"),
            ("src/Zebra.cs", "public sealed class Zebra\n{\n    public int Stripes() => 3;\n}\n"));
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("the zebra", All) { Worked = [new(Id(queries, "Chain.First"), Edited: false)] });

        Assert.Equal(["src/Chain.cs", "src/Zebra.cs", "src/Third.cs"], pack.Nodes.Select(id => queries.Card(id).Path).Distinct(StringComparer.Ordinal));
        Assert.Contains(" | called by Second", Line(pack, queries, "Third.Go"), StringComparison.Ordinal);
    }

    [Fact]
    public void EachWalkedEdge_IsSaidAsTheNodeItReachesStandsToTheNodeItWasReachedFrom()
    {
        Assert.Equal(
            ["calls Run", "called by Run", "base of Run", "derives from Run", "mixed into Run", "mixes in Run", "implemented by Run", "implements Run", "overridden by Run", "overrides Run", "answers Run", "dispatches to Run", "tests Run", "tested by Run", "named by Run"],
            CodebaseContextPack.Walked.Select(edge => CodebaseContextPack.Phrase(new GraphStep("x", edge.Side, edge.Kind, CodeConfidences.Exact), "Run")));
    }

    /// <summary>
    /// A hub is gone through like any node: every caller of a method sixty call is in the pack, each scored by the sixtieth
    /// share of what the hub carries on - so the node the hub calls, one share of one, stands above all sixty, and the
    /// hub's line says no hub. Red with the hub left not gone through (Crowd).
    /// </summary>
    [Fact]
    public async Task ThePack_WalksThroughAHubScoredDown()
    {
        using var tree = await TreeAsync(("src/Hub.cs", CodebaseGraphToolTests.HubFile(60)));
        var queries = await QueriesAsync(tree);
        var request = new ContextPackRequest("Review it.", All) { Worked = [new(Id(queries, "Demo.Hubs.Hub.M0"), Edited: false)] };

        var whole = CodebaseContextPack.Make(queries, request with { Tokens = Wide });
        var small = CodebaseContextPack.Make(queries, request with { Tokens = 600 });

        Assert.EndsWith(" | called by M0", Line(whole, queries, "Demo.Hubs.Hub.Center"), StringComparison.Ordinal);
        Assert.Contains(" | called by Center", Line(whole, queries, "Demo.Hubs.Hub.Leaf"), StringComparison.Ordinal);
        Assert.All(Enumerable.Range(1, 59), at => Assert.EndsWith(" | calls Center", Line(whole, queries, $"Demo.Hubs.Hub.M{at}"), StringComparison.Ordinal));
        Assert.DoesNotContain(" | hub", whole.Text, StringComparison.Ordinal);

        // Best first: what the hub calls before the hub's sixty callers, which go on to the pages after it.
        Assert.Contains(Id(queries, "Demo.Hubs.Hub.Leaf"), small.Nodes);
        Assert.DoesNotContain(Id(queries, "Demo.Hubs.Hub.M59"), small.Nodes);
        Assert.Contains(Pages(small).SelectMany(page => page.Lines), line => line.Id == Id(queries, "Demo.Hubs.Hub.M59"));
    }

    /// <summary>
    /// The pack is pages, best first: page 1 is the step's size, and its last line says how to ask for the next; each
    /// page after it is the walk going on, at the same size, its first line naming it, each saying that more follows and the
    /// last that it is the last -
    /// and every node of the pack is on one page, each once, page 1 of a smaller size the head of a larger one's. Red with
    /// the pack cut at its cap, what did not fit left out.
    /// </summary>
    [Fact]
    public async Task ThePack_IsBestFirstPages_PageOneAtItsSize()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var request = new ContextPackRequest(ContextPackFixtures.CSharpTasks[1].Text, All);
        var wide = CodebaseContextPack.Make(queries, request with { Tokens = Wide });

        var cut = CodebaseContextPack.Make(queries, request with { Tokens = 300 });
        var pages = Pages(cut);
        var nodes = pages.SelectMany(page => page.Lines).Select(line => line.Id).OfType<string>().ToList();

        Assert.True(cut.Tokens <= 300, cut.Text);
        Assert.True(cut.More);
        Assert.Equal(cut.Text, pages[0].Text);
        Assert.EndsWith($" tokens; context pack page 1 · more follows: ask graph for pack with page: 2 for the next", cut.Text, StringComparison.Ordinal);
        Assert.All(pages, page => Assert.True(page.Tokens <= 300, page.Text));
        Assert.All(pages.Skip(1), page => Assert.StartsWith($"codebase graph: context pack page {page.Page}\n", page.Text, StringComparison.Ordinal));
        Assert.All(pages.Skip(1).SkipLast(1), page => Assert.EndsWith($" tokens; context pack page {page.Page} · more follows: ask graph for pack with page: {page.Page + 1} for the next", page.Text, StringComparison.Ordinal));
        Assert.EndsWith($" tokens; context pack page {pages.Count} · the last", pages[^1].Text, StringComparison.Ordinal);
        Assert.Null(cut.Page(pages.Count + 1));
        Assert.Equal(nodes.Count, nodes.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(Pages(wide).SelectMany(page => page.Lines).Select(line => line.Id).OfType<string>().Order(StringComparer.Ordinal), nodes.Order(StringComparer.Ordinal));
        Assert.Superset(cut.Nodes.ToHashSet(StringComparer.Ordinal), wide.Nodes.ToHashSet(StringComparer.Ordinal));
    }

    /// <summary>A pack that fits its page is one page, whose last line says nothing is left out.</summary>
    [Fact]
    public async Task APackThatFitsItsPage_IsOnePage_NothingLeftOut()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);

        var whole = CodebaseContextPack.Make(queries, new ContextPackRequest("`Order.Total`", All) { Tokens = Wide });

        Assert.False(whole.More);
        Assert.Null(whole.Page(2));
        Assert.Matches($"\n{whole.Nodes.Count} node\\(s\\), ~{whole.Tokens} of {Wide} tokens; nothing left out$", whole.Text);
    }

    [Fact]
    public async Task APageTooSmallForItsFirstAndLastLines_GivesNoPack()
    {
        using var tree = await ShopAsync();

        var pack = CodebaseContextPack.Make(await QueriesAsync(tree), new ContextPackRequest("`Order.Total`", All) { Tokens = 30 });

        Assert.Equal(string.Empty, pack.Text);
        Assert.Empty(pack.Nodes);
        Assert.Null(pack.Page(1));
        Assert.False(pack.More);
    }

    [Fact]
    public async Task ASectionsHeader_CountsTowardTheCap_WithItsFirstLine()
    {
        using var tree = await ShopAsync();
        var (queries, changes) = await ChangedAsync(tree, ("src/Pricing/LoyaltyDiscount.cs", "total * 0.95m", "total * 0.90m"));
        var request = new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes, Tokens = Wide };
        var whole = CodebaseContextPack.Make(queries, request);
        var changed = whole.Lines[0].Text;
        var alone = Encoding.UTF8.GetByteCount(whole.Text.Split('\n')[0]) + 1 + CodebaseContextPack.LastLineRoom + Encoding.UTF8.GetByteCount(changed) + 1;

        var narrow = CodebaseContextPack.Make(queries, request with { Tokens = EstimatedTokens.OfBytes(alone) });
        var room = CodebaseContextPack.Make(queries, request with { Tokens = EstimatedTokens.OfBytes(alone + Encoding.UTF8.GetByteCount("changed:") + 1) });

        Assert.DoesNotContain(changed, narrow.Text, StringComparison.Ordinal);
        Assert.Equal(["changed:", changed], room.Text.Split('\n')[1..3]);
    }

    [Fact]
    public async Task ACapOfZero_GivesNoPack()
    {
        using var tree = await ShopAsync();

        var pack = CodebaseContextPack.Make(await QueriesAsync(tree), new ContextPackRequest("`Order.Total`", All) { Tokens = 0 });

        Assert.Equal(string.Empty, pack.Text);
        Assert.Empty(pack.Nodes);
        Assert.Equal(0, pack.Tokens);
        Assert.Null(pack.Page(1));
        Assert.NotEmpty(pack.Seeds);
    }

    [Fact]
    public async Task TheReadRule_LeavesOutAndCountsANode_NeverNamesIt_AndIsNotGoneThrough()
    {
        // Third is reached from First only through Pass, in a file the step may not read.
        using var tree = await TreeAsync(
            ("src/Chain.cs", "public static class Chain\n{\n    public static void First()\n    {\n        Secret.Pass();\n    }\n\n    public static void Third()\n    {\n    }\n}\n"),
            ("secret/Secret.cs", "public static class Secret\n{\n    public static void Pass()\n    {\n        Chain.Third();\n    }\n}\n"));
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("`First` and `Secret.Pass`", path => !path.StartsWith("secret/", StringComparison.Ordinal)));

        Assert.DoesNotContain("secret/", pack.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Pass", pack.Text, StringComparison.Ordinal);
        Assert.EndsWith(" | named", Line(pack, queries, "Chain.First"), StringComparison.Ordinal);
        Assert.Null(LineOrNull(pack, queries, "Chain.Third"));
        Assert.EndsWith("; 2 in files the step may not read left out", pack.Text, StringComparison.Ordinal);
        Assert.Equal(2, pack.Refused);
    }

    /// <summary>
    /// A page of a pack says how many nodes the read rule left out as far as its page was laid, and that it is so far: a node
    /// reached only past what page 1 holds is not counted on page 1, which walks no further than it needs, and is on the
    /// last. Red where page 1 is laid with every page after it.
    /// </summary>
    [Fact]
    public async Task APageOfAPack_SaysHowManyTheReadRuleLeftOutSoFar_AndTheLastOfTheWholeWalk()
    {
        // Far.Late calls the hub's last leaf, so the walk meets it only once it has gone through the hub's sixty callers.
        using var tree = await TreeAsync(
            ("src/Hub.cs", CodebaseGraphToolTests.HubFile(60)),
            ("secret/Far.cs", "public static class Far\n{\n    public static void Late()\n    {\n        Demo.Hubs.Hub.C59();\n    }\n}\n"));
        var queries = await QueriesAsync(tree);
        var request = new ContextPackRequest("Review it.", path => !path.StartsWith("secret/", StringComparison.Ordinal))
        {
            Worked = [new(Id(queries, "Demo.Hubs.Hub.M0"), Edited: false)],
            Tokens = 600,
        };

        var pack = CodebaseContextPack.Make(queries, request);
        var pages = Pages(pack);

        Assert.True(pages.Count > 1, pack.Text);
        Assert.DoesNotContain(Id(queries, "Demo.Hubs.Hub.C59"), pack.Nodes);
        Assert.Equal(0, pack.Refused);
        Assert.DoesNotContain("left out", pack.Text, StringComparison.Ordinal);
        Assert.EndsWith(" · the last; 1 in files the step may not read left out", pages[^1].Text, StringComparison.Ordinal);
        Assert.DoesNotContain(pages, page => page.Text.Contains("secret/", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TheFilesTheStepWrites_SeedTheirDeclarations_AndAWorkingSetItsNodes_AnEditedOneAboveTheRest()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var used = Id(queries, "Shop.Orders.OrderLine.Amount");
        var edited = Id(queries, "Shop.Reports.SalesReport.Sales");

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("nothing here matches", All) { Writes = Covered("src/Storage/Memory*.cs"), Worked = [new(used, Edited: false), new(edited, Edited: true), new("gone:node", Edited: true)] });

        // The edited node of the working set stands above every other; a used one above the files' declarations - a node
        // the walk reaches can weigh past a used one, its edges summed, but never past an edited one.
        var nodes = pack.Nodes.ToList();

        Assert.Equal(edited, nodes[0]);
        Assert.True(nodes.IndexOf(used) < nodes.IndexOf(Id(queries, "Shop.Storage.MemoryOrderStore.Save")), $"the working set's used node is below a file's declaration:\n{pack.Text}");
        Assert.EndsWith(" | edited before", Line(pack, queries, "Shop.Reports.SalesReport.Sales"), StringComparison.Ordinal);
        Assert.EndsWith(" | used before", Line(pack, queries, "Shop.Orders.OrderLine.Amount"), StringComparison.Ordinal);
        Assert.EndsWith(" | in a file the step writes", Line(pack, queries, "Shop.Storage.MemoryOrderStore.Save"), StringComparison.Ordinal);
        Assert.EndsWith(" | implemented by MemoryOrderStore", Line(pack, queries, "Shop.Storage.IOrderStore"), StringComparison.Ordinal);
        Assert.True(pack.Text.Split('\n')[0].Contains("packed from the task: 2 working set node(s), 5 declaration(s) of the files the step writes", StringComparison.Ordinal), pack.Text);
    }

    [Fact]
    public async Task APromptThatNamesAndMatchesNothing_SaysSoOnItsFirstLine()
    {
        using var tree = await ShopAsync();

        var pack = CodebaseContextPack.Make(await QueriesAsync(tree), new ContextPackRequest("zzz qqq", All));

        Assert.Equal(2, pack.Text.Split('\n').Length);
        Assert.EndsWith("; packed from the task: nothing in it names or matches a node the view holds - ask the graph tool", pack.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.StartsWith("0 node(s), ~", pack.Text.Split('\n')[1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnderChangeFirst_WithNoChange_OrNoneReadable_OrNoDeclarationChanged_ThePackIsTheTasks_AndItsFirstLineSaysWhy()
    {
        using var tree = await ShopAsync();
        var head = await tree.HeadAsync();
        var queries = await QueriesAsync(tree);
        var task = new ContextPackRequest("`Order.Total`", All) { From = ContextPackFrom.Changes };
        var alone = CodebaseContextPack.Make(queries, task with { From = ContextPackFrom.Task });

        var none = CodebaseContextPack.Make(queries, task with { Changes = new CodebaseGraphChanges(head, [], []) });
        var unbased = CodebaseContextPack.Make(queries, task);
        var unread = CodebaseContextPack.Make(queries, task with { ChangesUnread = "git could not compare\r\n  the tree with it.\n" });
        var undeclared = CodebaseContextPack.Make(queries, task with { Changes = new CodebaseGraphChanges(head, ["README.md"], []) });

        var commit = head;
        Assert.Contains($", 0 file(s) differing from its base {commit}; no change against its base, so packed from the task: 1 node(s) it names", none.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains("; its changes could not be read (git could not compare the tree with it), so packed from the task: 1 node(s) it names", unread.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains($", 1 file(s) differing from its base {commit}; no declaration among them changed, so packed from the task: ", undeclared.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains("; no base to compare with, so packed from the task: 1 node(s) it names", unbased.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Equal(alone.Nodes, none.Nodes);
        Assert.Equal(alone.Nodes, unread.Nodes);
        Assert.DoesNotContain("\nchanged:\n", none.Text, StringComparison.Ordinal);
    }

    /// <summary>
    /// Under change-first, a differing file the view could not compare - generated now, and kept out under exclude, so no
    /// extract tells its declarations - is listed ahead of what the pack lists, with why, under a section of its own that
    /// the first line names, and the line never says no declaration changed while one was not compared: what it changed
    /// is not known.
    /// </summary>
    [Fact]
    public async Task UnderChangeFirst_AFileThatCouldNotBeCompared_IsListed_AndNoDeclarationIsSaidUnchanged()
    {
        using var tree = await CodebaseGraphTree.CreateAsync(new CodebaseGraphShape([], [], null, ExcludeGenerated: true, CodebaseGraphShape.DefaultMapTokens));
        tree.Over([.. CodeGraphExtractors.OfThisBuild.All]);
        tree.Write("src/Grows.cs", "public static class Grows\n{\n}\n");
        await tree.CommitAsync();
        await tree.SyncAsync();
        var based = await tree.HeadAsync();
        tree.Write("src/Grows.cs", "// <auto-generated/>\npublic static class Grows\n{\n}\n");
        var read = (await tree.CheckAsync(null, null, "src/Grows.cs")).Read;
        var changes = await tree.Service.ChangesAsync(tree.Request(), read, based, _token);

        var pack = CodebaseContextPack.Make(new CodebaseGraphQueries(read), new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes });

        var lines = pack.Text.Split('\n');
        Assert.Contains($", 1 file(s) differing from its base {based}; 1 differing file(s) could not be compared, each listed under '{CodebaseContextPack.NotCompared}', so packed from the task: ", lines[0], StringComparison.Ordinal);
        Assert.DoesNotContain("no declaration", lines[0], StringComparison.Ordinal);
        Assert.Equal([CodebaseContextPack.NotCompared, "src/Grows.cs (kept out as generated code)"], lines[1..3]);
        Assert.DoesNotContain(pack.Lines, line => line.Text.StartsWith("src/Grows.cs (", StringComparison.Ordinal));

        // Beside a file compared, the line says no declaration among the rest changed; one the step may not read is never named.
        var some = changes with { Files = ["README.md", .. changes.Files] };
        var beside = CodebaseContextPack.Make(new CodebaseGraphQueries(read), new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = some });
        var unreadable = CodebaseContextPack.Make(new CodebaseGraphQueries(read), new ContextPackRequest("Review it.", path => path != "src/Grows.cs") { From = ContextPackFrom.Changes, Changes = some });

        Assert.Contains($", 2 file(s) differing from its base {based}; 1 differing file(s) could not be compared, each listed under '{CodebaseContextPack.NotCompared}'; no declaration among the rest changed, so packed from the task: ", beside.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains($", 1 file(s) differing from its base {based}; no declaration among them changed, so packed from the task: ", unreadable.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain("Grows", unreadable.Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnderChangeFirst_ADeclarationTakenOut_IsListedAsTheBaseHeldIt_AndOneAdded_SaysSo()
    {
        using var tree = await ShopAsync();
        var file = Path.Combine(tree.Tree, "src", "Storage", "MemoryOrderStore.cs");
        var text = await File.ReadAllTextAsync(file, _token);
        await File.WriteAllTextAsync(file, text.Replace("    public IReadOnlyList<Order> All() => [.. _orders.Values];\n", "    public int Count() => _orders.Count;\n", StringComparison.Ordinal), _token);
        var (queries, changes) = await ChangedAsync(tree, null, "src/Storage/MemoryOrderStore.cs");

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes });

        var lines = pack.Text.Split('\n');
        Assert.Equal("changed:", lines[1]);
        Assert.EndsWith(" | added", lines[2], StringComparison.Ordinal);
        Assert.Contains("public int Count()", lines[2], StringComparison.Ordinal);
        Assert.Equal($"removed member Shop.Storage.MemoryOrderStore.All | was src/Storage/MemoryOrderStore.cs:17-17 at {changes!.Base}", lines[3]);
    }

    /// <summary>
    /// Under change-first from what a step's work item changed itself, which is told from no one commit: the first line
    /// says so and names no commit, a declaration with no lines told is only said changed, one added where the item took
    /// it out of another file is said moved from that file, and one taken out is said to have been in its own, none with
    /// lines; and an item that changed nothing says so.
    /// </summary>
    [Fact]
    public async Task UnderChangeFirst_OfAWorkItemsOwnChanges_NoLineNamesACommit_OrLinesNothingTold()
    {
        const string Order = "src/Orders/Order.cs";
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var (total, order) = (queries.Card(Id(queries, "Shop.Orders.Order.Total")), queries.Card(Id(queries, "Shop.Orders.Order")));
        var task = new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes };
        var changes = new CodebaseGraphChanges(Base: null, ["src/Gone.cs", order.Path], [
            new CodeChangedNode(total.Id, total.Kind, total.Qualified, total.Path, total.Start, total.End, CodeChanges.Changed, [], order.Id),
            new CodeChangedNode(order.Id, order.Kind, order.Qualified, order.Path, order.Start, order.End, CodeChanges.Added, [], null),
            new CodeChangedNode(order.Id, order.Kind, order.Qualified, "src/Was.cs", 0, 0, CodeChanges.Removed, [], null),
            new CodeChangedNode("csharp:Gone", CodeNodeKinds.Type, "Gone", "src/Gone.cs", 0, 0, CodeChanges.Removed, [], null),
        ]);

        var pack = CodebaseContextPack.Make(queries, task with { Changes = changes });
        var none = CodebaseContextPack.Make(queries, task with { Changes = new CodebaseGraphChanges(Base: null, [], []) });
        var elsewhere = CodebaseContextPack.Make(queries, task with { Changes = changes with { Files = ["src/Other.cs"], Nodes = [] } });

        var lines = pack.Text.Split('\n');
        Assert.Equal(Order, order.Path);
        Assert.Contains(", 2 file(s) its work item changed itself; packed from those changes first - 3 declaration(s) added, changed or taken out, their tests, then their impact - then from the task: ", lines[0], StringComparison.Ordinal);
        Assert.DoesNotContain("its base", lines[0], StringComparison.Ordinal);
        Assert.Equal("changed:", lines[1]);
        Assert.EndsWith(" | moved from src/Was.cs", lines[2], StringComparison.Ordinal);
        Assert.EndsWith(" | changed", lines[3], StringComparison.Ordinal);
        Assert.Equal("removed type Gone | was in src/Gone.cs", lines[4]);
        Assert.Contains(", 0 file(s) its work item changed itself; it changed nothing, so packed from the task: ", none.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains(", 1 file(s) its work item changed itself; this view holds no declaration it changed in them, so packed from the task: ", elsewhere.Text.Split('\n')[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// Under change-first from a work item's own changes, a doubt of no one file is listed with the files that could not
    /// be compared, and while one stands no line says the item changed nothing, or no declaration of it.
    /// </summary>
    [Fact]
    public async Task UnderChangeFirst_ADoubtOfNoOneFile_IsListed_AndNothingIsSaidUnchanged()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var total = queries.Card(Id(queries, "Shop.Orders.Order.Total"));
        var task = new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes };
        var doubted = new CodebaseGraphChanges(Base: null, [], []) { Doubts = ["what 'f1' took of agent 'a1' is not known:\r\n its record is gone"] };
        var both = doubted with { Files = ["src/Other.cs", total.Path], Uncompared = [new CodeUncomparedFile("src/Other.cs", "its blob could not be read")] };
        var led = both with { Nodes = [new CodeChangedNode(total.Id, total.Kind, total.Qualified, total.Path, total.Start, total.End, CodeChanges.Changed, [], null)] };

        var alone = CodebaseContextPack.Make(queries, task with { Changes = doubted }).Text.Split('\n');
        var beside = CodebaseContextPack.Make(queries, task with { Changes = both }).Text.Split('\n');
        var leads = CodebaseContextPack.Make(queries, task with { Changes = led }).Text.Split('\n');

        Assert.Contains($", 0 file(s) its work item changed itself; 1 doubt(s) of what it changed, each listed under '{CodebaseContextPack.NotCompared}', so packed from the task: ", alone[0], StringComparison.Ordinal);
        Assert.Equal([CodebaseContextPack.NotCompared, "any file (what 'f1' took of agent 'a1' is not known: its record is gone)"], alone[1..3]);
        Assert.Contains($", 2 file(s) its work item changed itself; 1 changed file(s) could not be compared and 1 doubt(s) of what it changed, each listed under '{CodebaseContextPack.NotCompared}', so packed from the task: ", beside[0], StringComparison.Ordinal);
        Assert.Equal(["src/Other.cs (its blob could not be read)", "any file (what 'f1' took of agent 'a1' is not known: its record is gone)"], beside[2..4]);
        Assert.Contains($"each listed under '{CodebaseContextPack.NotCompared}'; packed from those changes first - 1 declaration(s) added, changed or taken out, ", leads[0], StringComparison.Ordinal);
    }

    /// <summary>
    /// Under change-first, the impact of what changed is walked best first from it: their tests - carried whole, so a
    /// test of a direct caller among them - under a section of their own, then every other node the walk reaches, by its
    /// score: what overrides a changed member, what answers one through dispatch and what derives from a changed type,
    /// before its callers and theirs, as far as the walk goes.
    /// </summary>
    [Fact]
    public async Task UnderChangeFirst_TheImpactIsListedBestFirst_TheirTestsAhead_EveryCallerAsFarAsItGoes()
    {
        using var tree = await TreeAsync(
            ("src/Shape.cs", "public interface IMeasure\n{\n    double Measure();\n}\n\npublic class Shape : IMeasure\n{\n    public virtual double Area()\n    {\n        return 0;\n    }\n\n    public double Measure() => 1;\n}\n"),
            ("src/Circle.cs", "public sealed class Circle : Shape\n{\n    public override double Area()\n    {\n        return 3;\n    }\n}\n"),
            ("src/Geometry.cs", "public static class Geometry\n{\n    public static double Total(Shape shape)\n    {\n        return shape.Area();\n    }\n}\n"),
            ("src/Report.cs", "public static class Report\n{\n    public static double Print(Shape shape)\n    {\n        return Geometry.Total(shape);\n    }\n}\n"),
            ("tests/ShapeTests.cs", "using Xunit;\n\npublic sealed class ShapeTests\n{\n    [Fact]\n    public void Area_IsZero()\n    {\n        Assert.Equal(0, new Shape().Area());\n    }\n\n    [Fact]\n    public void Total_IsTheArea()\n    {\n        Assert.Equal(0, Geometry.Total(new Shape()));\n    }\n}\n"));
        var file = Path.Combine(tree.Tree, "src", "Shape.cs");
        await File.WriteAllTextAsync(file, (await File.ReadAllTextAsync(file, _token)).Replace("double Measure();", "double Measure(); // in units", StringComparison.Ordinal).Replace("public class Shape : IMeasure\n{\n", "public class Shape : IMeasure\n{\n    // a shape\n", StringComparison.Ordinal).Replace("return 0;", "return 0.0;", StringComparison.Ordinal), _token);
        var (queries, changes) = await ChangedAsync(tree, null, "src/Shape.cs");

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes, Tokens = Wide });

        // Nothing in the task names a node, so no task section follows the impact.
        var lines = pack.Text.Split('\n');
        var sections = lines.Where(line => line.EndsWith(':') && !line.Contains(" | ", StringComparison.Ordinal)).ToList();
        Assert.Equal(["changed:", "their tests:", "their impact:"], sections);
        var impact = lines.SkipWhile(line => line != "their impact:").Skip(1).TakeWhile(line => line.Contains(" | ", StringComparison.Ordinal)).ToList();
        Assert.Equal(
            ["Shape.Measure", "Circle", "Circle.Area", "Geometry.Total", "Report.Print"],
            impact.Select(line => pack.Nodes.Select(id => queries.Card(id)).Single(card => line.StartsWith(card.Handle + " ", StringComparison.Ordinal)).Qualified));
        // Circle's constructor, which the compiler makes, chains to Shape's - a call it binds to the type that declares no
        // constructor - so Circle is reached by that call and by its derivation at one score, and named by the first.
        // Geometry.Total and Report.Print take a Shape, which changed: each is reached by that name, as near as a call of Area and nearer than one of Total.
        Assert.Equal(
            [" | answers Measure", " | calls Shape", " | overrides Area", " | names Shape", " | names Shape"],
            impact.Select(line => line[line.LastIndexOf(" | ", StringComparison.Ordinal)..]));
        var tests = lines.SkipWhile(line => line != "their tests:").Skip(1).TakeWhile(line => line != "their impact:").ToList();
        // Total_IsTheArea makes a Shape, which is nearer than its test of Total: a test stands with the tests however it is reached.
        Assert.Equal([" | tests Area", " | makes Shape"], tests.Select(line => line[line.LastIndexOf(" | ", StringComparison.Ordinal)..]));
    }

    /// <summary>
    /// A member reached from one it answers is listed without its callers where they are that member's, whose line counts
    /// them; one with a caller of its own, or that calls something, says both. Red where each implementation's line counts an
    /// interface's callers again.
    /// </summary>
    [Fact]
    public async Task AMemberReachedFromOneItAnswers_SaysItsCallers_WhereTheyAreNotAllThatMembers()
    {
        using var tree = await TreeAsync(
            ("src/Shapes.cs", "public interface IShape\n{\n    double Area();\n}\n\npublic class Round : IShape\n{\n    public double Area() => 3;\n}\n\npublic class Flat : IShape\n{\n    public double Area() => 0;\n}\n\npublic class Tall : IShape\n{\n    public double Area() => Heights.Of();\n}\n\npublic static class Heights\n{\n    public static double Of() => 2;\n}\n"),
            ("src/Sums.cs", "public static class Sums\n{\n    public static double One(IShape shape) => shape.Area();\n\n    public static double Two(IShape shape) => shape.Area();\n\n    public static double Three(Flat flat) => flat.Area();\n}\n"));
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Read `IShape.Area`.", All) { Tokens = Wide });

        Assert.Equal(
            [
                " | 2 caller(s), 0 callee(s) | named",
                " | answers Area",
                " | 3 caller(s), 0 callee(s) | answers Area",
                " | 2 caller(s), 1 callee(s) | answers Area",
            ],
            new[] { "IShape.Area", "Round.Area", "Flat.Area", "Tall.Area" }.Select(name => After(Line(pack, queries, name))));
    }

    /// <summary>
    /// The callers of a chain of answers are counted on the line of its first member alone: an override's line, and that of an
    /// override of it, says what it overrides and no callers, for they are all the first member's. Red where an override is
    /// not read as answering what it overrides, and its line counts those callers again.
    /// </summary>
    [Fact]
    public async Task TheCallersOfAChainOfOverrides_AreCountedOnTheLineOfItsFirstMember()
    {
        using var tree = await TreeAsync(
            ("src/Shapes.cs", "public class Shape\n{\n    public virtual double Area() => 0;\n}\n\npublic class Round : Shape\n{\n    public override double Area() => 3;\n}\n\npublic class Disc : Round\n{\n    public override double Area() => 4;\n}\n"),
            ("src/Sums.cs", "public static class Sums\n{\n    public static double One(Shape shape) => shape.Area();\n\n    public static double Two(Shape shape) => shape.Area();\n}\n"));
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Read `Shape.Area`.", All) { Tokens = Wide });

        Assert.Equal(
            [
                " | 2 caller(s), 0 callee(s) | named",
                " | overrides Area",
                " | overrides Area",
            ],
            new[] { "Shape.Area", "Round.Area", "Disc.Area" }.Select(name => After(Line(pack, queries, name))));
    }

    /// <summary>
    /// Where a member in the middle of a chain of overrides has a caller of its own, its line says its callers - that one and
    /// those of the one it overrides - and an override of it, whose callers are all its own, says none: the nearest member up
    /// the chain whose line says its callers counts them, never the first, whose line counts but its own. Red where a member
    /// is held to the first of its chain alone.
    /// </summary>
    [Fact]
    public async Task TheCallersOfAnOverrideOfOneWithACallerOfItsOwn_AreCountedOnThatOnesLine()
    {
        using var tree = await TreeAsync(
            ("src/Shapes.cs", "public class Shape\n{\n    public virtual double Area() => 0;\n}\n\npublic class Round : Shape\n{\n    public override double Area() => 3;\n}\n\npublic class Disc : Round\n{\n    public override double Area() => 4;\n}\n"),
            ("src/Sums.cs", "public static class Sums\n{\n    public static double One(Shape shape) => shape.Area();\n\n    public static double Two(Round round) => round.Area();\n}\n"));
        var queries = await QueriesAsync(tree);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Read `Shape.Area`.", All) { Tokens = Wide });

        Assert.Equal(
            [
                " | 1 caller(s), 0 callee(s) | named",
                " | 2 caller(s), 0 callee(s) | overrides Area",
                " | overrides Area",
            ],
            new[] { "Shape.Area", "Round.Area", "Disc.Area" }.Select(name => After(Line(pack, queries, name))));
    }

    /// <summary>What a pack's line says after the place its node stands at.</summary>
    private static string After(string line) => line[line.IndexOf(" | ", line.IndexOf('#', StringComparison.Ordinal), StringComparison.Ordinal)..];

    [Fact]
    public async Task UnderChangeFirst_ADeclarationMovedBetweenFiles_IsSaidMoved_AndAPartChangedInEachFile_ListedForEach()
    {
        using var tree = await TreeAsync(
            ("src/A.cs", "public static class Mover\n{\n    public static int Go() => 1;\n}\n"),
            ("src/B.cs", "public static class Keeper\n{\n}\n"),
            ("src/Wide.A.cs", "public partial class Wide\n{\n    public int One() => 1;\n}\n"),
            ("src/Wide.B.cs", "public partial class Wide\n{\n    public int Two() => 2;\n}\n"));
        File.Delete(Path.Combine(tree.Tree, "src", "A.cs"));
        tree.Write("src/B.cs", "public static class Keeper\n{\n}\n\npublic static class Mover\n{\n    public static int Go() => 1;\n}\n");
        tree.Write("src/Wide.A.cs", "public partial class Wide\n{\n    // one\n    public int One() => 1;\n}\n");
        tree.Write("src/Wide.B.cs", "public partial class Wide\n{\n    // two\n    public int Two() => 2;\n}\n");
        await tree.SyncAsync();
        var read = (await tree.CheckAsync(null, null)).Read;
        var queries = new CodebaseGraphQueries(read);
        var changes = await tree.Service.ChangesAsync(tree.Request(), read, await tree.HeadAsync(), _token);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes });

        var changed = pack.Text.Split('\n').SkipWhile(line => line != "changed:").Skip(1).TakeWhile(line => line.Contains(" | ", StringComparison.Ordinal)).ToList();
        Assert.Contains(changed, line => line.Contains("public static class Mover | src/B.cs:5-8", StringComparison.Ordinal) && line.EndsWith(" | moved from src/A.cs:1-4", StringComparison.Ordinal));
        Assert.EndsWith(" | moved from src/A.cs:3-3", Line(pack, queries, "Mover.Go"), StringComparison.Ordinal);
        Assert.DoesNotContain(changed, line => line.StartsWith("removed ", StringComparison.Ordinal));
        Assert.Contains($"; packed from those changes first - {changed.Count} declaration(s) added, changed or taken out,", pack.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.Contains(changed, line => line.Contains("| src/Wide.A.cs:1-5", StringComparison.Ordinal) && line.EndsWith(" | changed at 3", StringComparison.Ordinal));
        Assert.Contains(changed, line => line.Contains("| src/Wide.B.cs:1-5", StringComparison.Ordinal) && line.EndsWith(" | changed at 3", StringComparison.Ordinal));
        Assert.Equal(pack.Nodes.Count, pack.Nodes.Distinct(StringComparer.Ordinal).Count());
    }

    /// <summary>
    /// Under change-first, a direct caller that is a hub is gone through like any node - its sixty callers in the impact,
    /// each scored down by its share - and generated code is last in each section.
    /// </summary>
    [Fact]
    public async Task UnderChangeFirst_ADirectCallerThatIsAHub_IsGoneThrough_ItsCallersScoredDown_AndGeneratedCodeIsLastInEachSection()
    {
        using var tree = await TreeAsync(
            ("src/Hub.cs", CodebaseGraphToolTests.HubFile(60)),
            ("src/Aaa.g.cs", "// <auto-generated/>\npublic static class Made\n{\n    public static void Go()\n    {\n        Demo.Hubs.Hub.Leaf();\n    }\n}\n"),
            ("src/Bbb.g.cs", "// <auto-generated/>\npublic static class Kept\n{\n    public static void Go()\n    {\n        Demo.Hubs.Hub.Leaf();\n    }\n}\n"),
            ("src/Zed.cs", "public static class Zed\n{\n    public static void Go()\n    {\n        Demo.Hubs.Hub.Leaf();\n    }\n}\n"));
        tree.Write("src/Hub.cs", CodebaseGraphToolTests.HubFile(60).Replace("    public static void Leaf()\n    {\n    }\n", "    public static void Leaf()\n    {\n        return;\n    }\n", StringComparison.Ordinal));
        tree.Write("src/Aaa.g.cs", "// <auto-generated/>\npublic static class Made\n{\n    public static void Go()\n    {\n        Demo.Hubs.Hub.Leaf();\n        Demo.Hubs.Hub.Leaf();\n    }\n}\n");
        var read = (await tree.CheckAsync(null, null, "src/Hub.cs", "src/Aaa.g.cs")).Read;
        var queries = new CodebaseGraphQueries(read);
        var changes = await tree.Service.ChangesAsync(tree.Request(), read, await tree.HeadAsync(), _token);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes, Tokens = Wide });

        var lines = pack.Text.Split('\n');
        var changed = lines.SkipWhile(line => line != "changed:").Skip(1).TakeWhile(line => line.Contains(" | ", StringComparison.Ordinal)).Select(Qualified).ToList();
        var impact = lines.SkipWhile(line => line != "their impact:").Skip(1).TakeWhile(line => line.Contains(" | ", StringComparison.Ordinal)).Select(Qualified).ToList();
        var callers = Enumerable.Range(0, 60).Select(at => $"Demo.Hubs.Hub.M{at.ToString(System.Globalization.CultureInfo.InvariantCulture)}").Order(StringComparer.Ordinal);
        Assert.Equal(["Demo.Hubs.Hub.Leaf", "Made.Go"], changed);
        Assert.Equal(["Demo.Hubs.Hub.Center", "Zed.Go", .. callers, "Kept.Go"], impact);
        Assert.EndsWith(" | calls Leaf", Line(pack, queries, "Demo.Hubs.Hub.Center"), StringComparison.Ordinal);
        Assert.EndsWith(" | calls Center", Line(pack, queries, "Demo.Hubs.Hub.M0"), StringComparison.Ordinal);
        Assert.DoesNotContain("hub,", pack.Text, StringComparison.Ordinal);

        string Qualified(string line) => pack.Nodes.Select(id => queries.Card(id)).Single(card => line.StartsWith(card.Handle + " ", StringComparison.Ordinal)).Qualified;
    }

    [Fact]
    public async Task UnderChangeFirst_EachChangedDeclaration_SaysWhereItsLinesDiffer_RunsAndPlacesLinesWereTakenOut()
    {
        using var tree = await TreeAsync(("src/Calc.cs", "public static class Calc\n{\n    public static int Sum(int a, int b)\n    {\n        var s = a;\n        s += b;\n        return s;\n    }\n\n    public static int Twice(int a)\n    {\n        var t = a;\n        t += a;\n        return t;\n    }\n}\n"));
        var (queries, changes) = await ChangedAsync(tree, ("src/Calc.cs", "        var s = a;\n        s += b;\n", "        var s = b;\n        s += a;\n"));
        tree.Write("src/Calc.cs", (await File.ReadAllTextAsync(Path.Combine(tree.Tree, "src", "Calc.cs"), _token)).Replace("        t += a;\n", string.Empty, StringComparison.Ordinal));
        (queries, changes) = await ChangedAsync(tree, null, "src/Calc.cs");

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes });

        Assert.EndsWith(" | changed at 5-6", Line(pack, queries, "Calc.Sum"), StringComparison.Ordinal);
        Assert.EndsWith(" | lines taken out after 12", Line(pack, queries, "Calc.Twice"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnderChangeFirst_APartTakenOutOfOneFile_IsSaidTakenOut_ThoughAnotherStillDeclaresIt_WhatItHeldWithIt()
    {
        using var tree = await TreeAsync(
            ("src/Wide.A.cs", "public partial class Wide\n{\n    public int One() => 1;\n}\n"),
            ("src/Wide.B.cs", "public partial class Wide\n{\n    public int Two() => 2;\n}\n"));
        var based = await tree.HeadAsync();
        File.Delete(Path.Combine(tree.Tree, "src", "Wide.B.cs"));
        await tree.SyncAsync();
        var read = (await tree.CheckAsync(null, null)).Read;
        var queries = new CodebaseGraphQueries(read);
        var changes = await tree.Service.ChangesAsync(tree.Request(), read, based, _token);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes });

        var lines = pack.Text.Split('\n');
        Assert.Equal(["changed:", $"removed type Wide | was src/Wide.B.cs:1-4 at {based}"], lines[1..3]);
        Assert.DoesNotContain("Two", pack.Text, StringComparison.Ordinal);
        Assert.Contains("; packed from those changes first - 1 declaration(s) added, changed or taken out,", lines[0], StringComparison.Ordinal);
    }

    [Fact]
    public async Task UnderChangeFirst_AChangedImplementation_HasTheInterfaceMemberThatDispatchesToIt_InItsImpact()
    {
        using var tree = await TreeAsync(("src/Square.cs", "public interface IArea\n{\n    int Area();\n}\n\npublic sealed class Square : IArea\n{\n    public int Area()\n    {\n        return 4;\n    }\n}\n"));
        var (queries, changes) = await ChangedAsync(tree, ("src/Square.cs", "return 4;", "return 9;"));

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", All) { From = ContextPackFrom.Changes, Changes = changes });

        Assert.Contains(" | dispatches to Area", Line(pack, queries, "IArea.Area"), StringComparison.Ordinal);
        Assert.Equal("their impact:", pack.Text.Split('\n')[^3]);
    }

    [Fact]
    public async Task UnderChangeFirst_AChangeInAFileTheStepMayNotRead_IsNeitherListedNorCounted_NorNamedAsWhereADeclarationMovedFrom()
    {
        using var tree = await TreeAsync(
            ("src/Target.cs", "public static class Target\n{\n    public static int Hit()\n    {\n        return 1;\n    }\n}\n"),
            ("secret/Hidden.cs", "public static class Hidden\n{\n    public static int Through()\n    {\n        return 1;\n    }\n\n    public static void Dropped()\n    {\n    }\n}\n"),
            ("secret/Mover.cs", "public static class Moving\n{\n    public static int Go() => 1;\n}\n"));
        var based = await tree.HeadAsync();
        tree.Write("src/Target.cs", "public static class Target\n{\n    public static int Hit()\n    {\n        return 2;\n    }\n}\n");
        tree.Write("secret/Hidden.cs", "public static class Hidden\n{\n    public static int Through()\n    {\n        return 2;\n    }\n}\n");
        File.Delete(Path.Combine(tree.Tree, "secret", "Mover.cs"));
        tree.Write("src/Moving.cs", "public static class Moving\n{\n    public static int Go() => 1;\n}\n");
        await tree.SyncAsync();
        var read = (await tree.CheckAsync(null, null)).Read;
        var queries = new CodebaseGraphQueries(read);
        var changes = await tree.Service.ChangesAsync(tree.Request(), read, based, _token);

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", path => !path.StartsWith("secret/", StringComparison.Ordinal)) { From = ContextPackFrom.Changes, Changes = changes });

        Assert.Contains($", 2 file(s) differing from its base {based}; packed from those changes first - 3 declaration(s) added, changed or taken out,", pack.Text.Split('\n')[0], StringComparison.Ordinal);
        Assert.DoesNotContain("secret", pack.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Through", pack.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Dropped", pack.Text, StringComparison.Ordinal);
        Assert.EndsWith(" | added", Line(pack, queries, "Moving"), StringComparison.Ordinal);
        Assert.EndsWith(" | added", Line(pack, queries, "Moving.Go"), StringComparison.Ordinal);
        Assert.True(pack.Refused >= 3);
    }

    [Fact]
    public async Task UnderChangeFirst_ACallerTheStepMayNotRead_IsListedNowhere_AndItsTestsAndCallersAreNotSaidAsIts()
    {
        using var tree = await TreeAsync(
            ("src/Target.cs", "public static class Target\n{\n    public static int Hit()\n    {\n        return 1;\n    }\n}\n"),
            ("secret/Hidden.cs", "public static class Hidden\n{\n    public static int Through()\n    {\n        return Target.Hit();\n    }\n}\n"),
            ("src/Far.cs", "public static class Far\n{\n    public static int Away() => Hidden.Through();\n}\n"),
            ("tests/HiddenTests.cs", "using Xunit;\n\npublic sealed class HiddenTests\n{\n    [Fact]\n    public void Through_Hits()\n    {\n        Assert.Equal(1, Hidden.Through());\n    }\n}\n"));
        var (queries, changes) = await ChangedAsync(tree, ("src/Target.cs", "return 1;", "return 2;"));

        var pack = CodebaseContextPack.Make(queries, new ContextPackRequest("Review it.", path => !path.StartsWith("secret/", StringComparison.Ordinal)) { From = ContextPackFrom.Changes, Changes = changes });

        Assert.Equal("changed:", pack.Text.Split('\n')[1]);
        Assert.DoesNotContain("Hidden", pack.Text.Replace("HiddenTests", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.DoesNotContain("Through", pack.Text.Replace("Through_Hits", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Null(LineOrNull(pack, queries, "Hidden.Through"));
        Assert.Null(LineOrNull(pack, queries, "Far.Away"));
        Assert.True(pack.Refused > 0);
    }

    [Fact]
    public async Task TheNearness_ItGives_RanksAPackNode_ThenAWrittenFile_ThenAChangedOne_ThenANamedPathOrName()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var changes = new CodebaseGraphChanges("base", ["src/Pricing/SeasonalDiscount.cs"], []);

        var request = new ContextPackRequest("`Order.Total`, `src/Checkout/Receipt.cs`, src/Pricing/LoyaltyDiscount.cs:9 and Charge", All) { Writes = Covered("src/Storage/**"), Changes = changes, Worked = [new(Id(queries, "Shop.Reports.SalesReport.Sales"), Edited: false)] };
        var near = CodebaseContextPack.NearOf(queries, request);
        var bare = CodebaseContextPack.NearOf(queries, request with { Tokens = 1 });

        // A node of the pack, or of a working set given; then the rest by where it is and what it is called.
        Assert.Equal(0, near.Of(queries.Card(Id(queries, "Shop.Orders.Order.Total"))));
        Assert.Empty(CodebaseContextPack.Make(queries, request with { Tokens = 1 }).Nodes);
        Assert.Equal(0, bare.Of(queries.Card(Id(queries, "Shop.Reports.SalesReport.Sales"))));
        Assert.Equal(1, bare.Of(queries.Card(Id(queries, "Shop.Storage.IOrderStore"))));
        Assert.Equal(2, bare.Of(queries.Card(Id(queries, "Shop.Pricing.SeasonalDiscount"))));
        Assert.Equal(3, bare.Of(queries.Card(Id(queries, "Shop.Checkout.Receipt"))));
        Assert.Equal(3, bare.Of(queries.Card(Id(queries, "Shop.Checkout.IPaymentGateway.Charge"))));
        Assert.Equal(3, bare.Of(queries.Card(Id(queries, "Shop.Pricing.LoyaltyDiscount.Apply"))));
        Assert.Equal(GraphNearness.Far, bare.Of(queries.Card(Id(queries, "Shop.Reports.SalesReport"))));
    }

    /// <summary>
    /// The nodes nearest a step's work are those page 1 of its pack lists, and those of the working sets it was given, though
    /// the walk that finds them takes the prompt's words only as it comes to them: whether the words alone seed it, what the
    /// work names fills the page, or both share it. Red where the words are taken too late, or never.
    /// </summary>
    [Theory]
    [InlineData(3000)]
    [InlineData(400)]
    [InlineData(250)]
    public async Task TheNearnessOfAWork_IsOfItsPacksFirstPage(int tokens)
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);
        var worked = Id(queries, "Shop.Reports.SalesReport.Sales");
        ContextPackRequest[] works =
        [
            new("the order's total and the discount of a season", All),
            new("`Order.Total` and `src/Checkout/Receipt.cs`: the discount", All),
            new("the receipt of a payment", All) { Writes = Covered("src/Storage/**"), Worked = [new(worked, Edited: true)] },
            new("the receipt of a payment", All) { From = ContextPackFrom.Changes, Changes = new CodebaseGraphChanges("base", ["src/Pricing/SeasonalDiscount.cs"], []) },
        ];

        foreach (var work in works.Select(work => work with { Tokens = tokens }))
        {
            var near = CodebaseContextPack.NearOf(queries, work);
            var listed = CodebaseContextPack.Make(queries, work).Nodes.Concat(work.Worked.Select(one => one.Id)).ToHashSet(StringComparer.Ordinal);

            Assert.NotEmpty(listed);
            Assert.Equal(listed.Order(StringComparer.Ordinal), queries.Nodes.Where(queries.IsWritten).Where(id => near.Of(queries.Card(id)) == 0).Order(StringComparer.Ordinal));
        }
    }

    /// <summary>
    /// Sources of a walk given later are asked for once, only as nothing at their most weight or above is left to settle, and
    /// the walk is the one it is with them given at its beginning. Red where they are asked for at the beginning, or after a
    /// place they should come before.
    /// </summary>
    [Fact]
    public void AWalksLaterSources_AreAskedForOnlyWhereItComesToThem_AndChangeNothingOfItsOrder()
    {
        GraphWalked[] first = [new("a", 5, 0, 0), new("b", CodebaseContextPack.WordWeight, 1, 0), new("c", 0.5, 2, 0)];
        GraphWalked[] later = [new("d", CodebaseContextPack.WordWeight, 3, 0), new("c", 1, 4, 0), new("e", 0.1, 5, 0)];
        var asked = 0;

        IEnumerable<GraphWalked> Walked(IEnumerable<GraphWalked> sources, Func<IEnumerable<GraphWalked>>? rest)
            => CodebaseContextPack.Walk(sources, _ => [], impact: false, _ => true, _ => false, rest);

        IEnumerable<GraphWalked> Later()
        {
            asked++;
            return later;
        }

        Assert.Equal(["a", "b"], Walked(first, Later).Take(2).Select(reach => reach.Id));
        Assert.Equal(0, asked);
        Assert.Equal(["a", "b", "d", "c", "e"], Walked(first, Later).Select(reach => reach.Id));
        Assert.Equal(1, asked);
        Assert.Equal(Walked([.. first, .. later], null).Select(reach => (reach.Id, reach.Score)), Walked(first, Later).Select(reach => (reach.Id, reach.Score)));
    }

    /// <summary>How near a node is takes a walk to know: <c>find</c> asks it only of nodes that tie. Red where it is asked of every one found.</summary>
    [Fact]
    public async Task Find_AsksHowNearANodeIs_OnlyWhereNodesTie()
    {
        using var tree = await TreeAsync(("src/A.cs", "public class A\n{\n    public void Go()\n    {\n    }\n}\n"), ("src/B.cs", "public class B\n{\n    public void Go()\n    {\n    }\n\n    public void Stay()\n    {\n    }\n}\n"));
        var queries = await QueriesAsync(tree);
        var asked = 0;
        var near = new GraphNearness(
            () =>
            {
                asked++;
                return ([], []);
            },
            path => path == "src/B.cs",
            [],
            []);

        Assert.Equal(["B.Stay"], queries.Find("Stay", null, null, 10, 0, near).Cards.Select(card => card.Qualified));
        Assert.Equal(0, asked);
        Assert.Equal(["B.Go", "A.Go"], queries.Find("Go", null, null, 10, 0, near).Cards.Select(card => card.Qualified));
        Assert.Equal(["B.Go", "A.Go"], queries.Find("Go", null, null, 10, 0, near).Cards.Select(card => card.Qualified));
        Assert.Equal(1, asked);
    }

    [Fact]
    public async Task Find_BreaksATieByTheNearnessItIsGiven_ThenById()
    {
        using var tree = await TreeAsync(("src/A.cs", "public class A\n{\n    public void Go()\n    {\n    }\n}\n"), ("src/B.cs", "public class B\n{\n    public void Go()\n    {\n    }\n}\n"));
        var queries = await QueriesAsync(tree);
        var near = new GraphNearness([], path => path == "src/B.cs", [], [], []);

        var plain = queries.Find("Go", null, null, 10, 0).Cards.Select(card => card.Qualified);
        var nearer = queries.Find("Go", null, null, 10, 0, near).Cards.Select(card => card.Qualified);

        Assert.Equal(["A.Go", "B.Go"], plain);
        Assert.Equal(["B.Go", "A.Go"], nearer);
    }

    [Fact]
    public async Task ANameWrittenWithSomeOfItsScopes_NamesEachNodeItEnds_AtADot()
    {
        using var tree = await ShopAsync();
        var queries = await QueriesAsync(tree);

        Assert.Equal("Shop.Orders.Order.Total", Assert.IsType<GraphResolve.Found>(queries.Resolve("Order.Total")).Card.Qualified);
        Assert.Equal("Shop.Orders.Order.Total", Assert.IsType<GraphResolve.Found>(queries.Resolve("Orders::Order.Total")).Card.Qualified);
        Assert.Equal("Shop.Pricing.LoyaltyDiscount.Apply", Assert.IsType<GraphResolve.Found>(queries.Resolve("LoyaltyDiscount.Apply")).Card.Qualified);
        Assert.IsType<GraphResolve.NotFound>(queries.Resolve("Discount.Apply"));
        Assert.IsType<GraphResolve.NotFound>(queries.Resolve("rder.Total"));

        using var two = await TreeAsync(("src/A.cs", "public class A\n{\n    public class Inner\n    {\n        public void Go()\n        {\n        }\n    }\n}\n"), ("src/B.cs", "public class B\n{\n    public class Inner\n    {\n        public void Go()\n        {\n        }\n    }\n}\n"));
        Assert.Equal(["A.Inner.Go", "B.Inner.Go"], Assert.IsType<GraphResolve.Candidates>((await QueriesAsync(two)).Resolve("Inner.Go")).Cards.Select(card => card.Qualified));
    }

    /// <summary>
    /// The walk goes through a set of candidates as no hop of its own, a place on each side it is come to by and on by that
    /// side alone: a member reaches what names the set from itself, and another member from what names them both - as it
    /// would had each reference an edge to each candidate, as sure as the reference - never from the set; and the walk itself
    /// - each place settled and each step followed - and the pack's walk, which asks a card of each node it reaches, are
    /// linear in what names a set and what the set holds together (each step counted, by <see cref="LinearWork.Holds"/>),
    /// never the two multiplied. A set's card names it by its members' names.
    /// </summary>
    [Fact]
    public void TheWalk_GoesThroughASetOfCandidatesOnEachSideAlone_AsAnEdgeToEachWouldLead_NeverTheirProduct()
    {
        const string A = "python:shop.a.A.save";
        const string B = "python:shop.b.B.save";
        const string Go = "python:shop.use.go";
        const string Keep = "python:shop.use.keep";

        var tree = AffectedTree.Of(
            ("shop/a.py", "class A:\n    def save(self):\n        return 1\n"),
            ("shop/b.py", "class B:\n    def save(self):\n        return 2\n"),
            ("shop/use.py", "def go(thing):\n    return thing.save()\n\n\ndef keep(thing):\n    return thing.save()\n"));
        var queries = tree.Queries;
        var set = queries.Card(CodeCandidateSet.IdOf(CodeEdgeKinds.Calls, [A, B]));
        Assert.True(queries.IsCandidates(set.Id));
        Assert.Equal((CodeNodeKinds.Candidates, "save", "save", string.Empty), (set.Kind, set.Name, set.Qualified, set.Path));

        var reached = CodebaseContextPack.BestFirst(queries, [new GraphWalked(A, 1, 0, 0)], CodebaseContextPack.Walked, impact: false, _ => true).ToList();

        Assert.Equal<(string, string?, int, GraphSide?, string?)>(
            [(A, null, 0, null, null), (Go, A, 1, GraphSide.In, CodeConfidences.Doubted), (Keep, A, 1, GraphSide.In, CodeConfidences.Doubted), (B, Go, 2, GraphSide.Out, CodeConfidences.Doubted)],
            [.. reached.Where(one => !queries.IsCandidates(one.Id)).Select(one => (one.Id, one.From, one.Hop, one.By?.Side, one.By?.Confidence))]);
        Assert.Equal([GraphSide.In, GraphSide.Out], reached.Where(one => queries.IsCandidates(one.Id)).Select(one => one.By!.Side));
        Assert.DoesNotContain(reached, one => one.From is { } from && queries.IsCandidates(from));

        static CodebaseGraphQueries Made(int many)
            => AffectedTree.Of(
                ("shop/calls.py", string.Concat(Enumerable.Range(0, many).Select(at => $"class C{at}:\n    def save(self):\n        return {at}\n\n\n"))),
                ("shop/use.py", string.Concat(Enumerable.Range(0, many).Select(at => $"def go{at}(thing):\n    return thing.save()\n\n\n")))).Queries;

        static List<GraphWalked> Walked(CodebaseGraphQueries queries) => [.. CodebaseContextPack.Walk([new GraphWalked("python:shop.calls.C0.save", 1, 0, 0)], id => queries.StepsWalked(id, CodebaseContextPack.Walked), impact: false, _ => true, queries.IsCandidates)];

        const int Many = 20;
        var walked = Walked(Made(Many));

        Assert.Equal((Many, Many), (walked.Count(one => one.Id.StartsWith("python:shop.calls.C", StringComparison.Ordinal)), walked.Count(one => one.Id.StartsWith("python:shop.use.go", StringComparison.Ordinal))));
        LinearWork.Holds(
            size =>
            {
                var made = Made(size);
                return () => Walked(made);
            },
            Many,
            "as many methods of one name as calls of it");
        LinearWork.Holds(
            size =>
            {
                var made = Made(size);
                return () =>
                {
                    var reached = CodebaseContextPack.BestFirst(made, [new GraphWalked("python:shop.calls.C0.save", 1, 0, 0)], CodebaseContextPack.Walked, impact: false, _ => true).ToList();
                    Assert.Equal((size, size), (reached.Count(one => one.Id.StartsWith("python:shop.calls.C", StringComparison.Ordinal)), reached.Count(one => one.Id.StartsWith("python:shop.use.go", StringComparison.Ordinal))));
                };
            },
            Many,
            "the pack's walk of as many methods of one name as calls of it, a card of each");
    }

    [Fact]
    public void EstimatedTokens_AreTheBytesOverFour_RoundedUp()
    {
        Assert.Equal(0, EstimatedTokens.Of(string.Empty));
        Assert.Equal(1, EstimatedTokens.Of("abcd"));
        Assert.Equal(2, EstimatedTokens.Of("abcde"));
        Assert.Equal(1, EstimatedTokens.Of("é"));
    }

    /// <summary>Every file read.</summary>
    private static readonly Func<string, bool> All = _ => true;

    /// <summary>What a step whose writes is <paramref name="pattern"/> covers.</summary>
    private static Func<string, bool> Covered(string pattern) => path => DssHarness.Core.Repository.GlobPattern.Parse(pattern).Matches(path);

    private const string Chain = "public static class Chain\n{\n    public static void First()\n    {\n        Second();\n    }\n\n    public static void Second()\n    {\n        Third();\n    }\n\n    public static void Third()\n    {\n        Fourth();\n    }\n\n    public static void Fourth()\n    {\n    }\n}\n";

    /// <summary>The C# shop, synced.</summary>
    internal static Task<CodebaseGraphTree> ShopAsync() => TreeAsync([.. ContextPackFixtures.CSharp]);

    /// <summary>A synced tree of <paramref name="files"/>, read by every implementation of this build.</summary>
    /// <summary>The tree of <paramref name="files"/> as a repository holds them, its C# files compiled by its project (<see cref="CodebaseGraphTree.RepositoryAsync"/>).</summary>
    internal static Task<CodebaseGraphTree> TreeAsync(params (string Path, string Text)[] files) => CodebaseGraphTree.RepositoryAsync(files);

    private static async Task<CodebaseGraphQueries> QueriesAsync(CodebaseGraphTree tree) => new((await tree.CheckAsync(null, null)).Read);

    /// <summary>The base's view once <paramref name="change"/> is applied to the tree - or once <paramref name="path"/> was changed by hand - and its changes against HEAD.</summary>
    private async Task<(CodebaseGraphQueries Queries, CodebaseGraphChanges? Changes)> ChangedAsync(CodebaseGraphTree tree, (string Path, string Old, string New)? change, string? path = null)
    {
        if (change is { } applied)
        {
            var file = Path.Combine(tree.Tree, applied.Path);
            var text = await File.ReadAllTextAsync(file, _token);
            Assert.Contains(applied.Old, text, StringComparison.Ordinal);
            await File.WriteAllTextAsync(file, text.Replace(applied.Old, applied.New, StringComparison.Ordinal), _token);
            path = applied.Path;
        }

        if (path is null)
        {
            return (await QueriesAsync(tree), null);
        }

        var read = (await tree.CheckAsync(null, null, path)).Read;
        return (new CodebaseGraphQueries(read), await tree.Service.ChangesAsync(tree.Request(), read, await tree.HeadAsync(), _token));
    }

    private static string Id(CodebaseGraphQueries queries, string qualified) => Assert.IsType<GraphResolve.Found>(queries.Resolve(qualified)).Card.Id;

    /// <summary>Every page of <paramref name="pack"/>, from 1 to its last.</summary>
    internal static IReadOnlyList<GraphTextPage> Pages(ContextPack pack)
    {
        var pages = new List<GraphTextPage>();

        for (var at = 1; pack.Page(at) is { } page; at++)
        {
            pages.Add(page);

            if (page.Last)
            {
                break;
            }
        }

        return pages;
    }

    private static string Line(ContextPack pack, CodebaseGraphQueries queries, string qualified)
        => LineOrNull(pack, queries, qualified) ?? throw new Xunit.Sdk.XunitException($"'{qualified}' is not in the pack:\n{pack.Text}");

    private static string? LineOrNull(ContextPack pack, CodebaseGraphQueries queries, string qualified)
        => queries.Resolve(qualified) is GraphResolve.Found found && pack.Nodes.Contains(found.Card.Id)
            ? pack.Text.Split('\n').Single(line => line.StartsWith(found.Card.Handle + " ", StringComparison.Ordinal))
            : null;
}
