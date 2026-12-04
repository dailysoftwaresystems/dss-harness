using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.FileSystem;
using DssHarness.Core.Results;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;
using ChangeAsked = DssHarness.Core.Testing.Affected.AffectedChange;

namespace DssHarness.Tests;

/// <summary>
/// The tests a work item's own changes affect, leg by leg (<see cref="AffectedTests"/>): the graph's answer in the
/// selection's words, and the units of a leg's listing its strategy says hold each test - each chosen once, more where
/// which cannot be told, never fewer, and nothing capped. Which unit of each runner holds which test is
/// <see cref="AffectedMatchTests"/>' and <see cref="AffectedStrategyTests"/>'.
/// </summary>
public sealed class AffectedTestsTests
{
    private const string Cart = CodebaseAffectedDoubtTests.Cart;
    private const string Runner = "a runner of the test's own";

    // ---- The graph's answer ----

    /// <summary>
    /// The graph's answer is told whole in the selection's words: each test a change reaches with its changes and its path,
    /// each a doubt adds, each doubt with the tests it adds, and every change asked of.
    /// </summary>
    [Fact]
    public void TheGraphsAnswer_IsToldInTheSelectionsWords()
    {
        var tree = AffectedTree.Of(
        [
            .. CodebaseAffectedDoubtTests.Projects,
            (Cart, "public class Cart { public void Add() { var box = new Box(); box.Fill(); } }\n"),
            ("src/Shop/Box.cs", "public class Box { public void Fill() { } }\n"),
            ("src/Shop/Hosted.cs", "public class Hosted : BackgroundService { public Hosted() { Cart.Begin(); } public void Run() { var box = new Box(); box.Fill(); } }\n"),
            ("tests/Shop/BoxTests.cs", "public class BoxTests { [Fact] public void Fills() { var box = new Box(); box.Fill(); } }\n"),
        ]);
        var fill = new GraphAffecting("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" };
        var run = new GraphAffecting("src/Shop/Hosted.cs") { Id = "csharp:Hosted.Run()" };
        var graph = tree.Affected(fill, run);
        var answer = AffectedTests.Of(graph);

        var fills = Assert.Single(answer.Tests);
        Assert.Equal(("csharp:BoxTests.Fills()", "tests/Shop/BoxTests.cs", "csharp:BoxTests"), (fills.Test.Id, fills.Test.Path, fills.Test.RunBy));
        Assert.Equal([new ChangeAsked("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" }], fills.Changes);
        Assert.Equal(["Box.Fill changed", "BoxTests.Fills tests Box.Fill"], Said(fills.Path));

        var shops = Assert.Single(answer.DoubtTests);
        Assert.Equal("csharp:ShopTests.Shops()", shops.Test.Id);
        Assert.Empty(shops.Changes);
        Assert.Equal(AffectedTree.Said(graph.PathOf(graph.DoubtTests[0])), Said(shops.Path));

        var doubt = Assert.Single(answer.Doubts);
        Assert.Equal(("unlinked", "src/Shop/Hosted.cs", "csharp:Hosted", graph.Doubts[0].Why, false), (doubt.Kind, doubt.Path, doubt.Id, doubt.Why, doubt.Unbounded));
        Assert.Equal(graph.Doubts[0].Projects, doubt.Projects);
        Assert.Equal(["csharp:BoxTests.Fills()", "csharp:ShopTests.Shops()"], doubt.Tests);

        Assert.Equal([new ChangeAsked("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" }, new ChangeAsked("src/Shop/Hosted.cs") { Id = "csharp:Hosted.Run()" }], answer.Changes);
        Assert.Empty(answer.Untested);
        Assert.Empty(answer.Programs);
        Assert.False(answer.ReachesNothing);
        Assert.Null(new AffectedAsk("item-1", "cart", [], answer).Problem());
    }

    /// <summary>
    /// What a test is listed by is flattened whole into the selection's own record, a name code makes among its groups as
    /// the graph says it: every member the graph tells of it.
    /// </summary>
    [Fact]
    public void ATest_IsFlattenedWhole()
    {
        var listed = new ExtractTest([CodeTestFrameworks.Catch2, CodeTestFrameworks.Doctest]) { Groups = ["Shop", null], Name = "adds", Title = "it adds", Cases = true, ByType = true, Tags = ["fast"] };
        var graph = new GraphAffectedTest("cpp:adds", listed, "Shop.adds", "tests/adds.cpp", 3, 9) { RunBy = "cpp:Shop.Fixture", Types = ["Outer", "Fixture"], Scope = "Shop", Files = ["tests/fixture.hpp", "tests/adds.cpp"] };

        var test = AffectedTest.Of(graph);

        Assert.Equal(("cpp:adds", "Shop.adds", "tests/adds.cpp", 3, 9), (test.Id, test.Qualified, test.Path, test.Start, test.End));
        Assert.Equal([CodeTestFrameworks.Catch2, CodeTestFrameworks.Doctest], test.Frameworks);
        Assert.Equal(["Shop", null], test.Groups!);
        Assert.Equal(("adds", "it adds", true, true), (test.Name, test.Title, test.Cases, test.ByType));
        Assert.Equal(["fast"], test.Tags!);
        Assert.Equal(("cpp:Shop.Fixture", "Shop"), (test.RunBy, test.Scope));
        Assert.Equal(["Outer", "Fixture"], test.Types);
        Assert.Equal(["tests/fixture.hpp", "tests/adds.cpp"], test.Files);
        Assert.Null(test.Problem());

        // Where code makes every name, none is said.
        var made = AffectedTest.Of(graph with { Listed = new ExtractTest([]) });
        Assert.Equal((null, null, null), (made.Groups, made.Name, made.Tags));
    }

    /// <summary>
    /// A doubt given of what could not be told adds the tests of the projects it names, and takes none away; one of no file
    /// leaves every test of a leg in doubt, and the leg runs whole, saying why.
    /// </summary>
    [Fact]
    public void ADoubtGivenOfWhatCouldNotBeTold_AddsItsProjectsTests_AndOfNoFile_LeavesEveryLegWhole()
    {
        var tree = AffectedTree.Of(
        [
            .. CodebaseAffectedDoubtTests.Projects,
            (Cart, "public class Cart { public void Add() { } }\n"),
            ("src/Shop/Box.cs", "public class Box { public void Fill() { } }\n"),
            ("tests/Shop/BoxTests.cs", "public class BoxTests { [Fact] public void Fills() { var box = new Box(); box.Fill(); } }\n"),
        ]);
        var add = new GraphAffecting(Cart) { Id = "csharp:Cart.Add()" };
        var fill = new GraphAffecting("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" };
        var cart = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, Cart, "a side of it could not be read") { Projects = [CodebaseAffectedDoubtTests.Shop] };
        var anywhere = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, string.Empty, "the agent could not be weighed");

        var bounded = AffectedTests.Of(CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [cart]));
        var told = Assert.Single(bounded.Doubts);

        Assert.Equal((GraphAffectedDoubts.Untold, Cart, false), (told.Kind, told.Path, told.Unbounded));
        Assert.Equal([CodebaseAffectedDoubtTests.Shop], told.Projects);
        Assert.Equal(["csharp:BoxTests.Fills()"], bounded.Tests.Select(reach => reach.Test.Id));
        Assert.Equal(["csharp:ShopTests.Shops()"], bounded.DoubtTests.Select(reach => reach.Test.Id));
        Assert.Equal(["csharp:BoxTests.Fills()", "csharp:ShopTests.Shops()"], told.Tests);
        Assert.Empty(bounded.Unbounded);

        var whole = AffectedTests.Of(CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [anywhere]));
        var every = Assert.Single(whole.Doubts);

        Assert.True(every.Unbounded);
        Assert.Empty(every.Projects);
        Assert.Null(every.Problem());
        Assert.Equal([every], whole.Unbounded);

        var leg = AffectedTests.Units("unit", Ask(whole), Holds(), new TestListing([new TestUnit("BoxTests", []), new TestUnit("ShopTests", [])]));

        Assert.Equal((true, "untold: the agent could not be weighed"), (leg.Whole, leg.WholeBecause));
        Assert.Empty(leg.Names);
    }

    /// <summary>
    /// A program the changes reach is told with its path, and each change read in full that reaches no test with all it
    /// reached: what the flow's checks judge.
    /// </summary>
    [Fact]
    public void AProgramReached_AndAChangeThatReachesNoTest_AreTold()
    {
        var tree = AffectedTree.Of(
            ("src/size.hpp", "int size();\n"),
            ("src/size.cpp", "#include \"size.hpp\"\nint size() { return 1; }\n"),
            ("tests/size_main.cpp", "#include \"../src/size.hpp\"\nint check() { return size(); }\nint main() { return check(); }\n"),
            ("tests/other_main.cpp", "int main() { return 0; }\n"));
        var graph = tree.Affected("src/size.cpp", "cpp:size()");
        var answer = AffectedTests.Of(graph);

        var program = Assert.Single(answer.Programs);
        Assert.Equal("cpp:tests/size_main.cpp:main()", program.Id);
        Assert.Equal(["size changed", "check calls size", "main calls check"], Said(program.Path));
        Assert.Empty(answer.Tests);

        // A program reached is something the changes select, though no test is: a leg whose units run programs runs whole for it.
        Assert.False(answer.ReachesNothing);
        Assert.Equal(graph.Untested.Select(ChangeAsked.Of), answer.Untested.Select(untested => untested.Change));
        Assert.Equal(graph.Untested.SelectMany(graph.ReachedBy).Select(step => step.Id), answer.Untested.SelectMany(untested => untested.Reached).Select(step => step.Id));
    }

    // ---- A leg's units ----

    /// <summary>
    /// Each unit that holds a test is chosen once, in the listing's order, with the tests it holds, the changes that
    /// selected it and the path to the first: those the changes reach first, then those a doubt adds; a unit that holds only
    /// a test the graph knows and nothing reached is not chosen. The strategy is asked once for each test, each it knows
    /// besides among them.
    /// </summary>
    [Fact]
    public void EachUnitHoldingATest_IsChosenOnce_InTheListingsOrder_WithWhatSelectedIt()
    {
        TestUnit a = new("A", []), b = new("B", []), c = new("C", []), d = new("D", []);
        var one = Test("One");
        var two = Test("Two");
        var three = Test("Three");
        var strategy = Holds((one, [c, a]), (two, [a]), (three, [d]));

        var leg = AffectedTests.Units(
            "unit",
            Ask(tests: [Reached(one, "src/One.cs"), Reached(two, "src/Two.cs", "src/One.cs")], doubtTests: [Reached(three)], known: ["B"]),
            strategy,
            new TestListing([a, b, c, d]));

        Assert.Equal(["A changes One,Two src/One.cs,src/Two.cs", "C changes One src/One.cs", "D doubt Three "], leg.Units.Select(Said));
        Assert.Equal(["One changed"], Said(leg.Units[0].Path));
        Assert.Equal(["A", "C", "D"], leg.Names);
        Assert.Equal(("unit", 4, false, null), (leg.Leg, leg.Listed, leg.Whole, leg.WholeBecause));
        Assert.Empty(leg.Doubts);
        Assert.Empty(leg.Elsewhere);
        Assert.Null(leg.Problem());
        Assert.Equal(4, strategy.Asked);
    }

    /// <summary>
    /// A unit is chosen with every unit it must run in one process with, which holds no test of its own and none of its
    /// changes: each group is walked once, however many of its units hold a test.
    /// </summary>
    [Fact]
    public void AUnit_IsChosenWithTheUnitsItMustRunInOneProcessWith()
    {
        var upper = new TestUnit("Alpha.Cart", []) { Together = "Alpha.Cart" };
        var lower = new TestUnit("Alpha.cart", []) { Together = "Alpha.Cart" };
        var other = new TestUnit("Beta", []);
        var one = Test("One");

        var leg = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")], known: ["Beta"]), Holds((one, [lower])), new TestListing([upper, lower, other]));

        Assert.Equal(["Alpha.Cart changes  ", "Alpha.cart changes One src/One.cs"], leg.Units.Select(Said));
        Assert.Equal(["One changed"], Said(leg.Units[0].Path));
    }

    /// <summary>
    /// A leg whose command has its runner collect its tests by what the graph does not read - as the strategy reports it
    /// read them - is in doubt before anything of it is listed: it runs whole, naming each option, though the graph holds a
    /// unit of it for the test the changes reach; a leg whose command gives none chooses as ever.
    /// </summary>
    [Fact]
    public void ALegWhoseRunnerCollectsByWhatTheGraphDoesNotRead_RunsWhole_NamingEachOption()
    {
        var unit = new TestUnit("Cart", []);
        var one = Test("One");
        var ask = Ask(tests: [Reached(one, "src/One.cs")]);
        IReadOnlyList<string> collects = ["-c other.ini", "-p custom"];
        const string Why = "runner: a runner of the test's own is given '-c other.ini', '-p custom', which change what it collects as a test in a way the codebase graph does not read, so which of its units hold the tests the changes reach is not known";

        var whole = AffectedTests.WholeBy(ask, Holds((one, [unit])), collects);
        var leg = AffectedTests.Units("unit", ask, Holds((one, [unit])), new TestListing([unit]), collectsBy: collects);

        Assert.Equal(Why, whole!.Said);
        Assert.True(leg.Whole);
        Assert.Equal(Why, leg.WholeBecause);
        Assert.Empty(leg.Units);
        Assert.Null(AffectedTests.WholeBy(ask, Holds((one, [unit])), []));
        Assert.Equal(["Cart"], AffectedTests.Units("unit", ask, Holds((one, [unit])), new TestListing([unit]), collectsBy: []).Names);
    }

    /// <summary>
    /// A unit of the listing that no test the graph knows is held by - reached, added or any other it knows - may hold a test
    /// the changes reach: it runs, with the units it must run in one process with, under one match doubt of the leg that
    /// names each such unit by its name, and the leg's line counts them; a unit that runs already is none of them, a name
    /// any unit of which is held is known, and a known test of another framework is never asked of.
    /// </summary>
    [Fact]
    public void AListedUnitNoTestTheGraphKnowsIsHeldBy_Runs_ForAMatchDoubtNamingIt_AndItsLineCountsIt()
    {
        var reached = new TestUnit("Reached", []);
        var known = new TestUnit("Known", []);
        var alsoKnown = new TestUnit("Known", []);
        var named = new TestUnit("Named", []);
        var made = new TestUnit("Made", []) { Together = "made" };
        var madeToo = new TestUnit("MadeToo", []) { Together = "made" };
        var one = Test("One");
        var two = Test("Two");
        var elsewhere = Test("Elsewhere", CodeTestFrameworks.Jest);
        var strategy = Holds((one, [reached]), (two, [known]), (elsewhere, [made]));
        var ask = Ask(AffectedAnswer.None with { Tests = [Reached(one, "src/One.cs")], Known = [two, elsewhere] }) with { Named = [new("Named", AffectedNamers.Plan)] };
        var listing = new TestListing([reached, known, alsoKnown, named, made, madeToo]);

        var leg = AffectedTests.Units("unit", ask, strategy, listing, new TestListing([named]), _ => NamedChoice.Of([named]));

        Assert.Equal(["Reached changes One src/One.cs", "Named named  ", "Made doubt  ", "MadeToo doubt  "], leg.Units.Select(Said));
        var doubt = Assert.Single(leg.Doubts);
        Assert.Equal(("match", string.Empty, false), (doubt.Kind, doubt.Path, doubt.Unbounded));
        Assert.Equal(["Made", "MadeToo"], doubt.Units);
        Assert.Equal($"{Runner} listed 2 unit(s) that no test the codebase graph knows is held by, so whether the changes reach them is not known: 'Made', 'MadeToo'", doubt.Why);
        Assert.Null(leg.Problem());
        Assert.Equal(2, strategy.Asked);
        Assert.Equal("its changes chose 4 of its 6 unit(s), 1 of them named for it, 2 of them holding no test the codebase graph knows", leg.Describe());

        var everyKnown = AffectedTests.Units("unit", Ask(AffectedAnswer.None with { Tests = [Reached(one, "src/One.cs")], Known = [two] }), Holds((one, [reached]), (two, [known, alsoKnown])), new TestListing([reached, known]));

        Assert.Equal(["Reached"], everyKnown.Names);
        Assert.Empty(everyKnown.Doubts);
    }

    /// <summary>
    /// Every other test the graph knows travels with its answer - once for each type that runs it, never one a change
    /// reaches or a doubt adds - for a leg's listing is read against it: a unit none of them is held by is one the graph
    /// does not know.
    /// </summary>
    [Fact]
    public void EveryOtherTestTheGraphKnows_TravelsWithItsAnswer_OnceForEachTypeThatRunsIt()
    {
        var tree = AffectedTree.Of(
        [
            .. CodebaseAffectedDoubtTests.Projects,
            ("src/Shop/Box.cs", "public class Box { public void Fill() { } }\n"),
            ("tests/Shop/BoxTests.cs", "public class BoxTests { [Fact] public void Fills() { var box = new Box(); box.Fill(); } }\n"),
            ("tests/Shop/BaseTests.cs", "public abstract class BaseTests { [Fact] public void Holds() { } }\n"),
            ("tests/Shop/CartTests.cs", "public class CartTests : BaseTests { [Fact] public void Adds() { } }\n"),
        ]);
        var answer = AffectedTests.Of(tree.Affected(new GraphAffecting("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" }));

        Assert.Equal(["csharp:BoxTests.Fills()"], answer.Tests.Select(reach => reach.Test.Id));
        Assert.Equal(
            ["csharp:BaseTests.Holds() csharp:CartTests", "csharp:CartTests.Adds() csharp:CartTests", "csharp:OtherTests.Other() csharp:OtherTests", "csharp:ShopTests.Shops() csharp:ShopTests"],
            answer.Known.Select(test => $"{test.Id} {test.RunBy}").Order(StringComparer.Ordinal));
        Assert.Equal(["tests/Shop/CartTests.cs"], answer.Known.Single(test => test.Id == "csharp:BaseTests.Holds()").Files);
        Assert.Null(new AffectedAsk("item-1", "cart", [], answer).Problem());
    }

    /// <summary>
    /// Choosing among one group of units that run in one process, each holding a test the changes reach, is linear in the
    /// group: it is walked once, not once for each unit of it that holds a test.
    /// </summary>
    [Fact]
    public void AGroupWhoseEveryUnitHoldsATest_IsWalkedOnce()
    {
        LinearWork.Holds(
            size =>
            {
                var units = Enumerable.Range(0, size).Select(at => new TestUnit($"U{at:D5}", []) { Together = "one" }).ToList();
                var tests = Enumerable.Range(0, size).Select(at => Test($"T{at:D5}")).ToList();
                var strategy = Holds([.. tests.Select((test, at) => (test, new[] { units[at] }))]);
                var ask = Ask(tests: [.. tests.Select(test => Reached(test, "src/All.cs"))]);
                var listing = new TestListing(units);

                return () => Assert.Equal(size, AffectedTests.Units("unit", ask, strategy, listing).Units.Count);
            },
            200,
            "the units of one group, each holding a test");
    }

    /// <summary>
    /// Units of one name a listing holds are one choice, holding each one's tests and changes: the leg's line names a unit by
    /// its name, and its runner is given the name, which runs every unit of it - so the choice names no unit twice, and its
    /// line reads back as the choice it is, never refused.
    /// </summary>
    [Fact]
    public void UnitsOfOneName_AreOneChoice_HoldingEachOnesTests()
    {
        var first = new TestUnit("cart adds", []);
        var second = new TestUnit("cart adds", []);
        var other = new TestUnit("cart sums", []);
        var one = Test("One");
        var two = Test("Two");

        var leg = AffectedTests.Units(
            "unit",
            Ask(tests: [Reached(one, "src/One.cs"), Reached(two, "src/Two.cs")]),
            Holds((one, [first]), (two, [second, other])),
            new TestListing([first, other, second]));

        Assert.Equal(["cart adds changes One,Two src/One.cs,src/Two.cs", "cart sums changes Two src/Two.cs"], leg.Units.Select(Said));
        Assert.Null(leg.Problem());
    }

    /// <summary>Only a unit of the listing is ever chosen, by itself: a unit a strategy answers that it did not list is passed over, and a test only such units hold is a doubt.</summary>
    [Fact]
    public void OnlyAUnitOfTheListing_IsEverChosen()
    {
        var a = new TestUnit("A", []);
        var b = new TestUnit("B", []);
        var one = Test("One");
        var two = Test("Two");

        var leg = AffectedTests.Units(
            "unit",
            Ask(tests: [Reached(one, "src/One.cs"), Reached(two, "src/Two.cs")]),
            Holds((one, [new TestUnit("A", []), b]), (two, [new TestUnit("B", [])])),
            new TestListing([a, b]));

        Assert.Equal(["B changes One src/One.cs"], leg.Units.Select(Said));
        Assert.Equal((true, $"match at 'tests/Two.cs': no unit {Runner} listed holds the test 'Two'"), (leg.Whole, leg.WholeBecause));
    }

    /// <summary>A strategy that does not say which units hold a test holds none: each test the changes reach leaves its leg in doubt, and none is passed.</summary>
    [Fact]
    public void AStrategyThatDoesNotSay_LeavesItsLegInDoubt()
    {
        var one = Test("One", CodeTestFrameworks.XUnit);

        var leg = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")]), new Silent(), new TestListing([new TestUnit("One", [])]));

        Assert.Equal((true, $"match at 'tests/One.cs': no unit {Runner} listed holds the test 'One'"), (leg.Whole, leg.WholeBecause));
        Assert.Empty(leg.Units);
    }

    /// <summary>
    /// A test no unit holds is another leg's only where the graph names its frameworks, the runner names its own, and they
    /// share none: otherwise it may be this leg's, and the leg runs whole, saying which test. One a unit holds is chosen
    /// whatever its frameworks.
    /// </summary>
    /// <param name="test">The frameworks the graph says the test may be of.</param>
    /// <param name="runner">The frameworks the leg's runner runs.</param>
    /// <param name="elsewhere">Whether it is another leg's.</param>
    [Theory]
    [InlineData("jest", "xunit", true)]
    [InlineData("jest", "nunit,xunit", true)]
    [InlineData("xunit", "xunit", false)]
    [InlineData("jest,xunit", "xunit", false)]
    [InlineData("", "xunit", false)]
    [InlineData("jest", "", false)]
    public void ATestNoUnitHolds_IsAnotherLegs_OnlyWhereItIsOfNoFrameworkTheRunnerRuns(string test, string runner, bool elsewhere)
    {
        var one = Test("One", Words(test));
        var a = new TestUnit("A", []);

        var leg = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")], known: ["A"]), Holds(Words(runner)), new TestListing([a]));

        if (elsewhere)
        {
            Assert.Equal(["One"], leg.Elsewhere);
            Assert.Equal((false, null), (leg.Whole, leg.WholeBecause));
            Assert.Empty(leg.Doubts);
            Assert.Empty(leg.Names);
            return;
        }

        var doubt = Assert.Single(leg.Doubts);

        Assert.Equal((AffectedDoubtKinds.Match, "tests/One.cs", "One", true), (doubt.Kind, doubt.Path, doubt.Id, doubt.Unbounded));
        Assert.Equal(["One"], doubt.Tests);
        Assert.Equal((true, $"match at 'tests/One.cs': no unit {Runner} listed holds the test 'One'"), (leg.Whole, leg.WholeBecause));
        Assert.Empty(leg.Elsewhere);
        Assert.Empty(leg.Names);

        // Held, it is chosen, whatever it is of.
        var held = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")]), Holds(Words(runner), (one, [a])), new TestListing([a]));
        Assert.Equal(["A"], held.Names);
    }

    /// <summary>
    /// A doubt of the ask that no project bounds leaves every test of a leg in doubt: it runs whole, saying why, and is given
    /// no choice; one a project bounds adds its tests and leaves the leg's choice as it is.
    /// </summary>
    [Fact]
    public void ADoubtNoProjectBounds_LeavesTheLegWhole_AndOneAProjectBoundsDoesNot()
    {
        var a = new TestUnit("A", []);
        var one = Test("One");
        var anywhere = new AffectedDoubt(GraphAffectedDoubts.Untold, string.Empty, "the agent could not be weighed") { Unbounded = true };
        var cart = new AffectedDoubt(GraphAffectedDoubts.Untold, Cart, "a side of it could not be read") { Projects = [CodebaseAffectedDoubtTests.Shop], Tests = ["One"] };

        var whole = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")], doubts: [cart, anywhere]), Holds((one, [a])), new TestListing([a, new TestUnit("B", [])]));

        Assert.Equal((true, "untold: the agent could not be weighed"), (whole.Whole, whole.WholeBecause));
        Assert.Equal([cart, anywhere], whole.Doubts);
        Assert.Empty(whole.Units);
        Assert.Empty(whole.Names);
        Assert.Null(whole.Problem());
        Assert.Same(anywhere, AffectedTests.WholeBy(Ask(doubts: [cart, anywhere]), Holds()));
        Assert.Equal(whole.WholeBecause, AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")], doubts: [cart, anywhere]), Holds((one, [a])), null).WholeBecause);

        var bounded = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")], doubts: [cart], known: ["B"]), Holds((one, [a])), new TestListing([a, new TestUnit("B", [])]));

        Assert.Equal((false, null), (bounded.Whole, bounded.WholeBecause));
        Assert.Equal(["A"], bounded.Names);
    }

    /// <summary>
    /// A program the changes reach leaves a leg whose units run programs whole, for nothing says which unit runs it; a leg
    /// whose units are tests the graph sees records it and chooses as it does.
    /// </summary>
    [Fact]
    public void AProgramReached_LeavesALegWhoseUnitsRunProgramsWhole()
    {
        var program = new AffectedProgram("cpp:tests/size_main.cpp:main()", [new AffectedStep("cpp:size()", "size", "changed")]);
        var listing = new TestListing([new TestUnit("size", [])]);

        var runs = AffectedTests.Units("unit", Ask(programs: [program]), Holds() with { RunsPrograms = true }, listing);

        Assert.Equal(
            (true, $"program: the changes reach the program 'cpp:tests/size_main.cpp:main()', and nothing says which unit {Runner} listed runs it"),
            (runs.Whole, runs.WholeBecause));
        Assert.Equal(["cpp:tests/size_main.cpp:main()"], runs.Programs);
        Assert.Equal(("cpp:tests/size_main.cpp:main()", true), (runs.Doubts[0].Id, runs.Doubts[0].Unbounded));

        var tests = AffectedTests.Units("unit", Ask(programs: [program], known: ["size"]), Holds(), listing);

        Assert.Equal((false, null), (tests.Whole, tests.WholeBecause));
        Assert.Equal(["cpp:tests/size_main.cpp:main()"], tests.Programs);
        Assert.Empty(tests.Units);
        Assert.Empty(tests.Doubts);
    }

    /// <summary>
    /// A leg no one strategy serves, and every leg of a run with no codebase graph, runs whole, saying why; an ask whose
    /// answer reaches nothing selects nothing, unless a unit is named for its item, which always runs.
    /// </summary>
    [Fact]
    public void ALegNoStrategyServes_AndARunWithNoGraph_RunWhole_AndNothingSelectsNothing()
    {
        var one = Test("One");
        var unserved = AffectedTests.Unserved("unit", Ask(tests: [Reached(one, "src/One.cs")]), "no strategy of this build lists the tests 'make check' runs");

        Assert.Equal((0, true, "runner: no strategy of this build lists the tests 'make check' runs"), (unserved.Listed, unserved.Whole, unserved.WholeBecause));
        Assert.Empty(unserved.Units);
        Assert.Empty(unserved.Names);
        Assert.Null(unserved.Problem());

        var named = new AffectedNamed("CartTests", AffectedNamers.Plan);
        var none = AffectedAsk.NoGraph("item-1", "cart", [named], "the run keeps no codebase graph");
        var listing = new TestListing([new TestUnit("A", [])]);
        var leg = AffectedTests.Units("unit", none, Holds(), listing);

        Assert.Null(none.Problem());
        Assert.Equal((false, false), (none.Answer.ReachesNothing, none.SelectsNothing));
        Assert.Equal([named], none.Named);
        Assert.Equal((true, "noGraph: the run keeps no codebase graph"), (leg.Whole, leg.WholeBecause));

        var nothing = AffectedTests.Units("unit", Ask(known: ["A"]), Holds(), listing);

        Assert.Equal(
            (true, true, false),
            (AffectedAnswer.None.ReachesNothing, Ask().SelectsNothing, new AffectedAsk("item-1", "cart", [named], AffectedAnswer.None).SelectsNothing));
        Assert.Equal((false, null), (nothing.Whole, nothing.WholeBecause));
        Assert.Empty(nothing.Units);
        Assert.Empty(nothing.Names);
    }

    /// <summary>
    /// Every test is asked of once and every unit that holds one is chosen, however many: nothing is capped, and the
    /// strategy's work is counted, one question for each test.
    /// </summary>
    [Fact]
    public void EveryTestAndEveryUnit_IsChosen_HoweverMany_EachTestAskedOnce()
    {
        const int Pairs = 20_000;
        var units = Enumerable.Range(0, Pairs * 2).Select(at => new TestUnit($"U{at:D6}", []) { Together = $"P{at / 2:D6}" }).ToList();
        var tests = Enumerable.Range(0, Pairs).Select(at => Test($"T{at:D6}")).ToList();
        var strategy = Holds([.. tests.Select((test, at) => (test, new[] { units[at * 2] }))]);

        var leg = AffectedTests.Units("unit", Ask(tests: [.. tests.Select(test => Reached(test, "src/All.cs"))]), strategy, new TestListing(units));

        Assert.Equal(units.Select(unit => unit.Name), leg.Names);
        Assert.Equal(Pairs, strategy.Asked);
        Assert.Equal(Pairs, leg.Units.Count(unit => unit.Tests.Count == 1));
    }

    // ---- The record ----

    /// <summary>
    /// An ask is kept and read back as it was, a name code makes among a test's groups with it; any other list of it that
    /// holds a null is refused, as every list of a record is.
    /// </summary>
    [Fact]
    public void AnAsk_IsKeptAndReadBack_WithTheNamesCodeMakes()
    {
        using var temp = new TempDirectory();
        var fileSystem = new HarnessFactory().FileSystem;
        var test = Test("One", CodeTestFrameworks.Catch2) with { Groups = ["Shop", null], Tags = ["fast"], Types = ["CartTests"], Scope = "Shop", RunBy = "cpp:Shop.CartTests", Files = ["tests/CartTests.cpp"] };
        var ask = new AffectedAsk(
            "item-1",
            "cart",
            [new AffectedNamed("Shop.CartTests", AffectedNamers.Plan), new AffectedNamed("Shop.BoxTests", AffectedNamers.Check)],
            AffectedAnswer.None with
            {
                Tests = [Reached(test, "src/Cart.cpp")],
                Doubts = [new AffectedDoubt(GraphAffectedDoubts.Untold, "src/Cart.cpp", "a side of it could not be read") { Projects = ["cmake:src"], Tests = ["One"] }],
                Untested = [new AffectedUntested(new ChangeAsked("src/Print.cpp") { Id = "cpp:print()" }, [new AffectedStep("cpp:report()", "report", "calls print")])],
                Programs = [new AffectedProgram("cpp:main()", [])],
                Changes = [new ChangeAsked("src/Cart.cpp"), new ChangeAsked("src/Print.cpp") { Id = "cpp:print()" }],
            })
        {
            Unheld = [new AffectedUnheld("the fold's before could not be kept") { Fold = "fold-1" }],
        };
        var path = temp.Combine("ask.json");

        JsonStateFile.Write(fileSystem, path, ask);
        var read = JsonStateFile.Read<AffectedAsk>(fileSystem, path)!;

        Assert.Equivalent(ask, read, strict: true);
        Assert.Equal(["Shop", null], read.Answer.Tests[0].Test.Groups!);
        Assert.Null(read.Problem());

        var nulled = temp.WriteFile("nulled.json", File.ReadAllText(path).Replace("\"fast\"", "\"fast\", null", StringComparison.Ordinal));

        Assert.Throws<JsonException>(() => JsonStateFile.Read<AffectedAsk>(fileSystem, nulled));
    }

    /// <summary>A record that says what cannot be is refused, saying what.</summary>
    [Fact]
    public void ARecordThatSaysWhatCannotBe_IsRefused()
    {
        var a = new AffectedUnit("A", AffectedSources.Changes, [], [], []);

        Assert.Equal(
            "the doubt untold at 'src/Shop/Cart.cs' names no project and no unit, and says some project's tests answer it",
            new AffectedDoubt(GraphAffectedDoubts.Untold, Cart, "why").Problem());
        Assert.Null(new AffectedDoubt(AffectedDoubtKinds.Match, string.Empty, "why") { Units = ["A"] }.Problem());
        Assert.Equal("the doubt match at '' adds a unit that is empty", new AffectedDoubt(AffectedDoubtKinds.Match, string.Empty, "why") { Units = ["A", " "] }.Problem());
        Assert.Equal(
            $"a doubt is of the kind 'form', which is none of {string.Join(", ", AffectedDoubtKinds.All)}",
            new AffectedDoubt("form", Cart, "why") { Unbounded = true }.Problem());
        Assert.Equal("leg 'unit' says it runs whole and not why, or why and not that it does", new AffectedLeg("unit", 1, [], [], true, []).Problem());
        Assert.Equal("leg 'unit' chooses the unit 'A' twice", new AffectedLeg("unit", 1, [a, a], [], false, []).Problem());
        Assert.Equal("leg 'unit' says its selection and not every list it is made of", new AffectedLeg("unit", 1, [a], [], false, null!).Problem());
        Assert.Equal("leg 'unit' chooses a unit it says nothing of", new AffectedLeg("unit", 1, [null!], [], false, []).Problem());
        Assert.Equal("the unit 'A' says it was chosen and not every list of what chose it", new AffectedLeg("unit", 1, [a with { Changes = null! }], [], false, []).Problem());
        Assert.Equal(
            "the doubt untold says not where it is, the projects it names, the tests or the units it adds",
            new AffectedLeg("unit", 1, [], [new AffectedDoubt(GraphAffectedDoubts.Untold, Cart, "why") { Projects = null! }], false, []).Problem());
        Assert.Equal("the unit 'A' comes from 'plan', which is none of changes, doubt, named, kept, again", (a with { Source = "plan" }).Problem());
        Assert.Equal("leg 'unit' says of a name named for its item that is empty", new AffectedLeg("unit", 1, [], [], false, []) { Untold = [new(" ", "why")] }.Problem());
        Assert.Equal(
            "leg 'unit' says of a name named for its item that it is not known whether its runner lists it, and not why",
            new AffectedLeg("unit", 1, [], [], false, []) { Untold = [new("A", " ")] }.Problem());
        Assert.Equal(
            "leg 'unit' says both that its runner lists nothing for 'A' and that it is not known",
            new AffectedLeg("unit", 1, [], [], false, []) { Unlisted = ["A"], Untold = [new("A", "why")] }.Problem());
        Assert.Equal("it names the unit 'A' twice", (Ask() with { Named = [new("A", AffectedNamers.Plan), new("A", AffectedNamers.Check)] }).Problem());
        Assert.Equal("its schema is 2, and this build reads 1", (Ask() with { Schema = 2 }).Problem());
        Assert.Equal("it says not which other tests the graph knows", Ask(AffectedAnswer.None with { Known = null! }).Problem());
        Assert.Equal("the test 'Two' names no file", Ask(AffectedAnswer.None with { Known = [Test("Two") with { Path = " " }] }).Problem());
        Assert.Equal(
            "it holds the test 'One' twice",
            Ask(tests: [Reached(Test("One"), "src/One.cs")], doubtTests: [Reached(Test("One"))]).Problem());
    }

    /// <summary>
    /// An ask crosses to a host as the bytes it is kept as, and is read back whole there; what is no ask this build reads is
    /// refused, saying why, so a host runs nothing of a leg it cannot choose for.
    /// </summary>
    [Fact]
    public void AnAsk_CrossesToAHost_AsTheBytesItIsKeptAs()
    {
        var ask = Ask(tests: [Reached(Test("One", CodeTestFrameworks.Catch2) with { Groups = ["Shop", null] }, "src/One.cs")]) with
        {
            Named = [new AffectedNamed("Shop.CartTests", AffectedNamers.Plan)],
        };

        Assert.Equivalent(ask, AffectedAsk.OfCarried(Convert.ToBase64String(ask.Carried())), strict: true);

        var unread = Assert.Throws<HarnessException>(() => AffectedAsk.OfCarried("not base64!"));
        var wrong = Assert.Throws<HarnessException>(() => AffectedAsk.OfCarried(Convert.ToBase64String((ask with { Schema = 2 }).Carried())));

        Assert.Equal((HarnessExit.UsageError, HarnessExit.UsageError), (unread.ExitCode, wrong.ExitCode));
        Assert.StartsWith("--affected carries no work item's ask this build reads, so no test was run: ", unread.Message, StringComparison.Ordinal);
        Assert.Equal("--affected carries no work item's ask this build reads, so no test was run: its schema is 2, and this build reads 1.", wrong.Message);
    }

    /// <summary>
    /// The units its runner lists for the units named for the item, given them together, join the choice, each with the
    /// units it must run in one process with; and a unit it lists that the leg's own listing does not hold leaves the leg in
    /// doubt. What it listed nothing for is known of every name where it listed nothing, and of the one name given; of
    /// several, which listed nothing is not known, and is said so.
    /// </summary>
    [Fact]
    public void TheUnitsListedForTheNamedUnits_JoinTheChoice_AndWhatListedNothingIsSaidAsFarAsItIsKnown()
    {
        var a = new TestUnit("A", []);
        var b = new TestUnit("B", []) { Together = "fixture" };
        var c = new TestUnit("C", []) { Together = "fixture" };
        var listing = new TestListing([a, b, c]);
        var strategy = Holds((Test("A"), [a]));
        AffectedAsk Naming(params string[] names) => Ask(tests: [Reached(Test("A"), "src/A.cs")], known: ["B", "C"]) with { Named = [.. names.Select(name => new AffectedNamed(name, AffectedNamers.Plan))] };

        var named = new TestListing([b]);
        var asked = new List<string>();
        NamedChoice Reads(string name)
        {
            asked.Add(name);
            return NamedChoice.Of(named.Units.Where(unit => unit.Name == name));
        }

        var several = AffectedTests.Units("unit", Naming("B", "Gone"), strategy, listing, named, Reads);

        Assert.Equal([("A", AffectedSources.Changes), ("B", AffectedSources.Named), ("C", AffectedSources.Named)], several.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal(["Gone"], several.Unlisted);
        Assert.Empty(several.Untold);
        Assert.Equal(["B", "Gone"], asked);
        Assert.Equal((false, null), (several.Whole, several.WholeBecause));

        var unread = AffectedTests.Units("unit", Naming("B", "Gone"), strategy, listing, named, _ => NamedChoice.Unread("its runner's filter is not read here"));

        Assert.Empty(unread.Unlisted);
        Assert.Equal([new AffectedUntold("B", "its runner's filter is not read here"), new AffectedUntold("Gone", "its runner's filter is not read here")], unread.Untold);

        // What one name chose, and what names that listed nothing chose, needs no reading.
        asked.Clear();
        var none = AffectedTests.Units("unit", Naming("Gone", "Lost"), strategy, listing, new TestListing([]), Reads);
        var lone = AffectedTests.Units("unit", Naming("Gone"), strategy, listing, new TestListing([]), Reads);
        var found = AffectedTests.Units("unit", Naming("B"), strategy, listing, named, Reads);
        var unasked = AffectedTests.Units("unit", Naming("B"), strategy, listing);

        Assert.Empty(asked);
        Assert.Equal(["Gone", "Lost"], none.Unlisted);
        Assert.Empty(none.Untold);
        Assert.Equal(["Gone"], lone.Unlisted);
        Assert.Empty(lone.Untold);
        Assert.Equal((0, 0), (found.Unlisted.Count, found.Untold.Count));
        Assert.Empty(unasked.Unlisted);
        Assert.Equal([new AffectedUntold("B", "its runner was not given it to list")], unasked.Untold);
        Assert.Equal(
            "Leg 'unit' is given what its runner listed of the units named for the item, and not what each chose of it. (Parameter 'namedBy')",
            Assert.Throws<ArgumentException>(() => AffectedTests.Units("unit", Naming("B"), strategy, listing, named)).Message);

        // A unit its runner lists for the names and not among the leg's own runs only where it is named: chosen as the names
        // listed it, and dealt from there after the leg's own, so it runs - never a whole leg, whose command does not run it.
        var strayListing = new TestListing([new TestUnit("Z", []) { Source = "tests/Z.cs" }]);
        var stray = AffectedTests.Units("unit", Naming("Stray"), strategy, listing, strayListing, Reads);

        Assert.Equal((false, null), (stray.Whole, stray.WholeBecause));
        Assert.Equal([("A", AffectedSources.Changes), ("Z", AffectedSources.Named)], stray.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal(["A", "Z"], AffectedTests.Dealt(stray, listing, strayListing).Select(unit => unit.Name));
        Assert.Same(strayListing.Units[0], AffectedTests.Dealt(stray, listing, strayListing)[^1]);

        // A leg a test no unit holds leaves whole runs its command as written, which runs no such unit: said to have run
        // nowhere there, and dealt nothing.
        var strayWhole = AffectedTests.Units("unit", Ask(tests: [Reached(Test("Nope"), "src/Nope.cs")]) with { Named = [new AffectedNamed("Stray", AffectedNamers.Plan)] }, strategy, listing, strayListing, Reads);

        Assert.True(strayWhole.Whole);
        Assert.Equal(
            [new AffectedUntold("Z", "a runner of the test's own runs it only where it is named, and the leg ran whole, which does not run it: it ran nowhere here")],
            strayWhole.Untold);
        Assert.Empty(AffectedTests.Dealt(strayWhole, listing, strayListing));
        Assert.Equal(
            "Leg 'unit' is given no listing, and its ask alone does not leave it whole. (Parameter 'listing')",
            Assert.Throws<ArgumentException>(() => AffectedTests.Units("unit", Naming("B"), strategy, null)).Message);
    }

    /// <summary>
    /// A listing says where in its tree a leg's tests start - its root, a folder below it with <c>/</c> between, or none
    /// where they start outside it - so a unit's file is held to the graph's path of a test's by one rule.
    /// </summary>
    [Fact]
    public void ALegsListing_SaysTheFolderOfItsTreeItsTestsStartIn()
    {
        using var temp = new TempDirectory();
        var tree = temp.Combine("tree");

        Assert.Equal(string.Empty, ShardedTests.StartsIn(tree, tree));
        Assert.Equal("web/app", ShardedTests.StartsIn(tree, Path.Combine(tree, "web", "app")));
        Assert.Null(ShardedTests.StartsIn(tree, temp.Combine("elsewhere")));
    }

    // ---- The kit ----

    /// <summary>A test of no framework's but those given, named by its id, in a file of its own.</summary>
    private static AffectedTest Test(string id, params IReadOnlyList<string> frameworks)
        => new(id, id, $"tests/{id}.cs", 1, 1, frameworks) { Name = id };

    /// <summary><paramref name="test"/> as the changes at <paramref name="changes"/> reach it; as a doubt adds it, where none do.</summary>
    private static AffectedReach Reached(AffectedTest test, params string[] changes)
        => new(test, [.. changes.Select(path => new ChangeAsked(path))], [new AffectedStep(test.Id, test.Id, "changed")]);

    /// <summary>An item's ask of what is given.</summary>
    private static AffectedAsk Ask(AffectedAnswer answer) => new("item-1", "cart", [], answer);

    /// <summary>
    /// An item's ask of the tests, doubts and programs given, its graph knowing besides a test of each unit
    /// <paramref name="known"/> names (<see cref="Known"/>): every other unit a leg lists holds no test the graph knows.
    /// </summary>
    private static AffectedAsk Ask(
        IReadOnlyList<AffectedReach>? tests = null,
        IReadOnlyList<AffectedReach>? doubtTests = null,
        IReadOnlyList<AffectedDoubt>? doubts = null,
        IReadOnlyList<AffectedProgram>? programs = null,
        IReadOnlyList<string>? known = null)
        => Ask(AffectedAnswer.None with { Tests = tests ?? [], DoubtTests = doubtTests ?? [], Doubts = doubts ?? [], Programs = programs ?? [], Known = [.. (known ?? []).Select(Known)] });

    /// <summary>A test the graph knows besides those reached, which every strategy of the kit says the units of <paramref name="unit"/>'s name hold.</summary>
    private static AffectedTest Known(string unit) => Test($"{KnownPrefix}{unit}") with { Name = unit };

    /// <summary>What the id of a test <see cref="Known"/> made begins with.</summary>
    private const string KnownPrefix = "known:";

    /// <summary>A strategy of xUnit's tests that says each test is held by the units given with it, and by none otherwise.</summary>
    private static Told Holds(params (AffectedTest Test, TestUnit[] Units)[] held) => Holds([CodeTestFrameworks.XUnit], held);

    /// <summary>A strategy of the frameworks given that says each test is held by the units given with it, and by none otherwise.</summary>
    private static Told Holds(IReadOnlyList<string> frameworks, params (AffectedTest Test, TestUnit[] Units)[] held)
    {
        var units = held.ToDictionary(pair => pair.Test.Id, pair => pair.Units, StringComparer.Ordinal);

        return new Told((_, test) => units.GetValueOrDefault(test.Id, [])) { Frameworks = frameworks };
    }

    private static IReadOnlyList<string> Words(string text) => text.Length == 0 ? [] : text.Split(',');

    private static string Said(AffectedUnit unit) => $"{unit.Name} {unit.Source} {string.Join(',', unit.Tests)} {string.Join(',', unit.Changes.Select(change => change.Path))}";

    private static IReadOnlyList<string> Said(IEnumerable<AffectedStep> path) => [.. path.Select(step => $"{step.Name} {step.Said}")];

    /// <summary>A strategy of the test's own: it says which units hold a test as it is told, counting each question.</summary>
    private sealed record Told(Func<TestListing, AffectedTest, IEnumerable<TestUnit>> Answer) : ITestShardStrategy
    {
        /// <summary>How many tests it was asked of.</summary>
        public int Asked { get; private set; }

        public string Runner => AffectedTestsTests.Runner;

        public IReadOnlyList<string> Frameworks { get; init; } = [];

        public bool RunsPrograms { get; init; }

        public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("it is told nothing of names");

        public bool Matches(SplitTests tests) => false;

        public bool Reads(string program) => false;

        public string? Problem(SplitTests tests) => null;

        public Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken) => throw new NotSupportedException("Nothing is listed here.");

        public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next) => throw new NotSupportedException("Nothing is given here.");

        public IEnumerable<string> ListedAs(ReportedTest test) => [];

        public IEnumerable<TestUnit> Holding(TestListing listing, AffectedTest test)
        {
            Asked++;
            return test.Id.StartsWith(KnownPrefix, StringComparison.Ordinal) ? listing.Units.Where(unit => unit.Name == test.Name) : Answer(listing, test);
        }
    }

    /// <summary>A strategy of the test's own that leaves which units hold a test to the interface.</summary>
    private sealed class Silent : ITestShardStrategy
    {
        public string Runner => AffectedTestsTests.Runner;

        public bool RunsPrograms => false;

        public NamedChoice Named(SplitTests tests, TestListing listing, string name) => NamedChoice.Unread("it says nothing of names");

        public bool Matches(SplitTests tests) => false;

        public bool Reads(string program) => false;

        public string? Problem(SplitTests tests) => null;

        public Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken) => throw new NotSupportedException("Nothing is listed here.");

        public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next) => throw new NotSupportedException("Nothing is given here.");

        public IEnumerable<string> ListedAs(ReportedTest test) => [];
    }
}
