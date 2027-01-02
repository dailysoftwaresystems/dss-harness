using System.Text.Json;
using DssHarness.Core.Codebase;
using DssHarness.Core.Configuration;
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
    /// each doubt, one of a document adding none, each change that reaches no test, and every change asked of.
    /// </summary>
    [Fact]
    public void TheGraphsAnswer_IsToldInTheSelectionsWords()
    {
        var tree = AffectedTree.Of(
        [
            .. CodebaseAffectedDoubtTests.Projects,
            (Cart, "public class Cart { public void Add() { var box = new Box(); box.Fill(); } }\n"),
            ("src/Shop/Box.cs", "public class Box { public void Fill() { } }\n"),
            ("src/Shop/Hosted.cs", "public class Hosted { public void Run() { } }\n"),
            ("tests/Shop/BoxTests.cs", "public class BoxTests { [Fact] public void Fills() { var box = new Box(); box.Fill(); } }\n"),
        ]);
        var fill = new GraphAffecting("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" };
        var run = new GraphAffecting("src/Shop/Hosted.cs") { Id = "csharp:Hosted.Run()" };
        var untold = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, "docs/notes.md", "a side of it could not be read");
        var graph = CodebaseAffected.Of(tree.Queries, [fill, run], [tree.Before(tree, fill, run)], [untold]);
        var answer = AffectedTests.Of(graph);

        var fills = Assert.Single(answer.Tests);
        Assert.Equal(("csharp:BoxTests.Fills()", "tests/Shop/BoxTests.cs", "csharp:BoxTests"), (fills.Test.Id, fills.Test.Path, fills.Test.RunBy));
        Assert.Equal([new ChangeAsked("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" }], fills.Changes);
        Assert.Equal(["Box.Fill changed", "BoxTests.Fills tests Box.Fill"], Said(fills.Path));

        var doubt = Assert.Single(answer.Doubts);
        Assert.Equal((GraphAffectedDoubts.Untold, "docs/notes.md", "a side of it could not be read", false), (doubt.Kind, doubt.Path, doubt.Why, doubt.Unbounded));

        Assert.Equal([new ChangeAsked("src/Shop/Box.cs") { Id = "csharp:Box.Fill()" }, new ChangeAsked("src/Shop/Hosted.cs") { Id = "csharp:Hosted.Run()" }], answer.Changes);
        Assert.Equal(new ChangeAsked("src/Shop/Hosted.cs") { Id = "csharp:Hosted.Run()" }, Assert.Single(answer.Untested).Change);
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
    /// A doubt given of what could not be told of a file runs every test of its projects and takes none away; one of no file leaves what changed
    /// untold, and every leg runs whole, saying why.
    /// </summary>
    [Fact]
    public void ADoubtGivenOfAFile_RunsItsProjectsTests_AndOneOfNoFile_LeavesEveryLegWhole()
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
        var cart = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, Cart, "a side of it could not be read");
        var anywhere = new GraphAffectedDoubt(GraphAffectedDoubts.Untold, string.Empty, "the agent could not be weighed");

        var bounded = AffectedTests.Of(CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [cart]));
        Assert.Equal([(GraphAffectedDoubts.Lacking, "src/Shop/Shop.csproj", false), (GraphAffectedDoubts.Untold, Cart, false)], bounded.Doubts.Select(told => (told.Kind, told.Path, told.Unbounded)));
        Assert.Equal(["csharp:BoxTests.Fills()", "csharp:ShopTests.Shops()"], bounded.Tests.Select(reach => reach.Test.Id));
        Assert.Empty(bounded.Unbounded);

        var whole = AffectedTests.Of(CodebaseAffected.Of(tree.Queries, [add, fill], [tree.Before(tree, add, fill)], [anywhere]));
        var every = Assert.Single(whole.Doubts);

        Assert.True(every.Unbounded);
        Assert.Null(every.Problem());
        Assert.Equal([every], whole.Unbounded);

        var leg = AffectedTests.Units("unit", Ask(whole), Holds(), new TestListing([new TestUnit("BoxTests", []), new TestUnit("ShopTests", [])]));

        Assert.Equal((true, "untold: the agent could not be weighed"), (leg.Whole, leg.WholeBecause));
        Assert.Empty(leg.Names);
    }

    // ---- A leg's units ----

    /// <summary>
    /// Each unit that holds a test is chosen once, in the listing's order, with the tests it holds, the changes that
    /// selected it and the path to the first; a unit that holds only a test the graph knows and nothing reached, or none, is
    /// not chosen. The strategy is asked once for each test reached.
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
            Ask(tests: [Reached(one, "src/One.cs"), Reached(two, "src/Two.cs", "src/One.cs"), Reached(three, "src/Three.cs")], known: ["B"]),
            strategy,
            new TestListing([a, b, c, d]));

        Assert.Equal(["A changes One,Two src/One.cs,src/Two.cs", "C changes One src/One.cs", "D changes Three src/Three.cs"], leg.Units.Select(Said));
        Assert.Equal(["One changed"], Said(leg.Units[0].Path));
        Assert.Equal(["A", "C", "D"], leg.Names);
        Assert.Equal(("unit", 4, false, null), (leg.Leg, leg.Listed, leg.Whole, leg.WholeBecause));
        Assert.Empty(leg.Doubts);
        Assert.Empty(leg.Elsewhere);
        Assert.Null(leg.Problem());
        Assert.Equal(3, strategy.Asked);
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
    /// read them - says each option, and names each unit told to hold no test the graph
    /// knows, choosing none for it, never whole; a leg whose command gives none chooses as ever.
    /// </summary>
    [Fact]
    public void ALegWhoseRunnerCollectsByWhatTheGraphDoesNotRead_NamesEachOption_AndTheUnitsNoKnownTestIsIn_ChoosingNone()
    {
        var unit = new TestUnit("Cart", []);
        var one = Test("One");
        var ask = Ask(tests: [Reached(one, "src/One.cs")], known: ["Order"]);
        var listing = new TestListing([unit, new TestUnit("Order", []), new TestUnit("check_more", [])]);
        IReadOnlyList<string> collects = ["-c other.ini", "-p custom"];
        const string Why = "runner: a runner of the test's own is given '-c other.ini', '-p custom', which change what it collects as a test in a way the codebase graph does not read, so a test it collects by them alone is chosen for no change";

        var leg = AffectedTests.Units("unit", ask, Holds((one, [unit])), listing, collectsBy: collects);

        Assert.Null(AffectedTests.WholeBy(ask));
        Assert.Equal((false, null), (leg.Whole, leg.WholeBecause));
        Assert.Equal(["Cart changes One src/One.cs"], leg.Units.Select(Said));
        Assert.Equal([Why, Untold("'check_more'")], leg.Doubts.Select(doubt => doubt.Said));
        Assert.DoesNotContain(leg.Doubts, doubt => doubt.Unbounded);
        Assert.Null(leg.Problem());
        Assert.Equal(["Cart"], AffectedTests.Units("unit", ask, Holds((one, [unit])), listing, collectsBy: []).Names);
    }

    /// <summary>What was lacking to bind <paramref name="project"/>, taken whole with the files and the types given, whose tests may be of the frameworks given.</summary>
    private static AffectedLack Lack(string project, IReadOnlyList<string> files, IReadOnlyList<GraphDeclaredType> types, params string[] frameworks)
        => new($"csharp in '{project}'", "the SDK is not installed here: install it", [project], files, types, frameworks, [new ChangeAsked("src/None.cs")]);

    /// <summary>
    /// Of a project taken whole as its language's tool is lacking, a unit the graph knows no test of runs too, for the changes that
    /// come to it; one of any other project does not, whatever the graph knows of it, and the leg is not whole. Red where every unit
    /// that holds no test the graph knows runs.
    /// </summary>
    [Fact]
    public void AUnitOfAProjectTakenWhole_Runs_ThoughTheGraphKnowsNoTestOfIt_AndNoOtherProjects()
    {
        TestUnit known = new("A", []), inherits = new("B", []) { Sources = ["tests/B.cs"] }, elsewhere = new("C", []) { Sources = ["other/C.cs"] }, untold = new("D", []);
        var one = Test("One", CodeTestFrameworks.XUnit);
        var ask = Ask(AffectedAnswer.None with
        {
            Tests = [Reached(one, "src/None.cs")],
            Changes = [new ChangeAsked("src/None.cs")],
            Lacking = [Lack("tests/T.csproj", ["tests/B.cs", "tests/One.cs"], [], CodeTestFrameworks.XUnit)],
        });

        var leg = AffectedTests.Units("unit", ask, Holds((one, [known])), new TestListing([known, inherits, elsewhere, untold]));

        Assert.Equal(["A changes One src/None.cs", "B changes  src/None.cs"], leg.Units.Select(Said));
        Assert.Equal(["csharp in 'tests/T.csproj' is bound to nothing here", "B is of a project taken whole for it"], Said(leg.Units[1].Path));
        Assert.False(leg.Whole);
        Assert.Null(leg.Problem());
        Assert.Null(ask.Problem());
    }

    /// <summary>
    /// A class of a project taken whole runs whole though a change reaches one test of it the graph knows, or, where nothing
    /// reads the project's language, one is named for the item, and says why: the others are what the graph does not know. One of
    /// no such project runs that test alone. Red where the one test takes the place of the class.
    /// </summary>
    /// <param name="lacking">What the project taken whole is: of files bound to nothing, of a language nothing reads, or none.</param>
    /// <param name="only">The tests that run alone; null where the class runs whole.</param>
    /// <param name="because">Why it runs whole; null where it does not.</param>
    [Theory]
    [InlineData("bound", null, "it is of a project taken whole, for csharp in 'tests/T.csproj' is bound to nothing here")]
    [InlineData("unread", null, "it may be of a project of a language nothing reads, 'tests/T.fsproj'")]
    [InlineData("none", "Cart.Adds", null)]
    public void AClassOfAProjectTakenWhole_RunsWhole_ThoughAChangeReachesOneTestOfIt(string lacking, string? only, string? because)
    {
        static ListedTest Alone(string name) => new(name, "class") { Alone = name };

        var cart = new TestUnit("Cart", [Alone("Cart.Adds"), Alone("Cart.Inherited")]) { Sources = ["tests/Cart.cs"] };
        var adds = Test("id:Adds", CodeTestFrameworks.XUnit) with { Name = "Adds" };
        var ask = Ask(AffectedAnswer.None with
        {
            Tests = lacking == "unread" ? [] : [Reached(adds, "src/Cart.cs")],
            Changes = [new ChangeAsked("src/Cart.cs")],
            Lacking = lacking switch
            {
                "bound" => [Lack("tests/T.csproj", ["tests/Cart.cs"], [], CodeTestFrameworks.XUnit)],
                "unread" => [Lack("tests/T.fsproj", [], [], CodeTestFrameworks.XUnit) with { Unread = ["tests/T.fsproj"] }],
                _ => [],
            },
        }) with { Named = lacking == "unread" ? [new AffectedNamed("Cart.Adds", "a plan")] : [] };

        var leg = AffectedTests.Units("unit", ask, Holds((adds, [cart])), new TestListing([cart]));
        var unit = Assert.Single(leg.Units);

        Assert.Equal((only, because), (unit.Only is null ? null : string.Join(',', unit.Only), unit.WholeBecause));
        Assert.Equal((only is null ? 2 : 1, (string?)null), (Assert.Single(AffectedTests.Dealt(leg, new TestListing([cart]))).Tests.Count, leg.Problem()));
    }

    /// <summary>
    /// A unit that needs or cleans up what another unit the changes come to sets up runs whole, though a change reaches one test
    /// of it too, and says why: every test of it runs what that left. Red where the reached test takes the unit's place.
    /// </summary>
    /// <param name="cleans">Whether it cleans the fixture up rather than needs it.</param>
    /// <param name="because">Why it runs whole.</param>
    [Theory]
    [InlineData(false, "it needs what 'Start' sets up, which the changes come to")]
    [InlineData(true, "it cleans up what 'Start' sets up, which the changes come to")]
    public void AUnitOfAFixtureTheChangesComeTo_RunsWhole_ThoughAChangeReachesOneTestOfIt(bool cleans, string because)
    {
        static ListedTest Alone(string name) => new(name, "class") { Alone = name };

        var start = new TestUnit("Start", [Alone("Start.Opens")]) { Together = "db", Fixtures = new UnitFixtures("s", "Start", ["db"], [], []) };
        var uses = new TestUnit("Uses", [Alone("Uses.Reads"), Alone("Uses.Writes")]) { Together = "db", Fixtures = new UnitFixtures("u", "Uses", [], cleans ? [] : ["db"], cleans ? ["db"] : []) };
        AffectedTest opens = Test("id:Opens") with { Name = "Opens" }, reads = Test("id:Reads") with { Name = "Reads" };

        var leg = AffectedTests.Units("unit", Ask([Reached(opens, "src/Db.cs"), Reached(reads, "src/Read.cs")]), Holds((opens, [start]), (reads, [uses])), new TestListing([start, uses]));

        Assert.Equal([("Start", null, null), ("Uses", null, because)], leg.Units.Select(unit => (unit.Name, unit.Only?.Count, unit.WholeBecause)));
    }

    /// <summary>
    /// Where a project taken whole is of a language nothing reads, what it declares is told by none: each unit that holds no test the graph knows runs, as any may be its,
    /// saying so, and one that holds a test the graph knows, which no change reaches, does not.
    /// </summary>
    [Fact]
    public void AUnitThatHoldsNoTestTheGraphKnows_RunsForAProjectOfALanguageNothingReads_AndOneThatHoldsOneDoesNot()
    {
        TestUnit known = new("A", []), theirs = new("B", []);
        var one = Test("One", CodeTestFrameworks.XUnit);
        var lack = Lack("tests/T.fsproj", [], [], CodeTestFrameworks.XUnit) with { Unread = ["tests/T.fsproj"] };
        var ask = Ask(AffectedAnswer.None with { Known = [one], Changes = [new ChangeAsked("src/None.cs")], Lacking = [lack] });

        var leg = AffectedTests.Units("unit", ask, Holds((one, [known])), new TestListing([known, theirs]));

        Assert.Equal(["B changes  src/None.cs"], leg.Units.Select(Said));
        Assert.Equal("B holds no test the graph knows, as one of 'tests/T.fsproj' does", Said(leg.Units[0].Path)[^1]);
        Assert.False(leg.Whole);
        Assert.Equal(["tests/T.fsproj"], Assert.Single(AffectedAsk.OfCarried(Convert.ToBase64String(ask.Carried())).Answer.Lacking).Unread);
        Assert.Empty(AffectedTests.Units("unit", ask with { Answer = ask.Answer with { Lacking = [lack with { Unread = [] }] } }, Holds((one, [known])), new TestListing([known, theirs])).Units);
    }

    /// <summary>
    /// A leg whose runner runs no test of a project taken whole chooses nothing for it and is skipped before it is built where
    /// nothing else is selected; one that may run one the graph does not know is not.
    /// </summary>
    [Fact]
    public void ALegOfAnotherRunner_RunsNothingForAProjectTakenWhole()
    {
        var unit = new TestUnit("A", []) { Sources = ["tests/One.cs"] };
        var ask = Ask(AffectedAnswer.None with { Changes = [new ChangeAsked("src/None.cs")], Lacking = [Lack("tests/T.csproj", ["tests/One.cs"], [], CodeTestFrameworks.XUnit)] });
        var dart = Holds([CodeTestFrameworks.Dart]);

        Assert.Empty(AffectedTests.Units("unit", ask, dart, new TestListing([unit])).Units);
        Assert.True(ask.SelectsNothingOf([dart]));
        Assert.False(ask.SelectsNothingOf([Holds()]));
        Assert.Equal(["A"], AffectedTests.Units("unit", ask, Holds(), new TestListing([unit])).Names);
        Assert.True((ask with { Answer = ask.Answer with { Lacking = [] } }).SelectsNothingOf([Holds()]));
    }

    /// <summary>
    /// A runner that lists its units by their types gives those of a type a project taken whole declares: .NET's by a class's whole
    /// name, PHPUnit's by its namespace where its listing names no file, unittest's by the class's module and name.
    /// </summary>
    [Fact]
    public void ARunnerThatListsByTypes_GivesThoseTheProjectsDeclare()
    {
        var cart = Lack("tests/T", ["tests/test_cart.py"], [new GraphDeclaredType("Shop", ["CartTests"], ["tests/test_cart.py"]), new GraphDeclaredType(null, ["Outer", "Inner"], ["tests/test_cart.py"])]);

        Assert.Equal(["Shop.CartTests", "Outer+Inner"], new XunitShards().OfProjects(new TestListing([new("Shop.CartTests", []), new("Other.CartTests", []), new("CartTests", []), new("Outer+Inner", [])]), cart).Select(unit => unit.Name));
        Assert.Equal(["Shop\\CartTests"], new PhpUnitShards().OfProjects(new TestListing([new("Shop\\CartTests", []), new("Other\\CartTests", [])]), cart).Select(unit => unit.Name));
        Assert.Equal(
            ["tests.test_cart.CartTests.test_a", "tests.test_cart.Outer.Inner.test_b"],
            new UnittestShards().OfProjects(new TestListing([new("tests.test_cart.CartTests.test_a", []), new("tests.test_other.CartTests.test_a", []), new("tests.test_cart.Outer.Inner.test_b", [])]), cart).Select(unit => unit.Name));
    }

    /// <summary>
    /// unittest's units are single tests: of a class of a project taken whole that has a test of its own and inherits another, both run, though the graph
    /// knows the first alone. Red where a type the graph knows a test of is not among those the projects declare.
    /// </summary>
    [Fact]
    public void AClassWithATestOfItsOwn_InAProjectTakenWhole_RunsTheOnesItInheritsToo()
    {
        const string Suite = "lib/tests/test_cart.py";
        var tree = AffectedTree.Of(
            ("lib/pyproject.toml", "[project]\nname = \"lib\"\n"),
            (Suite, "import unittest\n\n\nclass CartTests(unittest.TestCase):\n    def test_own(self):\n        pass\n"))
            .Lacking(Suite, new ExtractLack("python", "Python is not installed here: install it") { Project = "lib/pyproject.toml" });
        var affected = tree.Affected(Suite);
        var lack = Assert.Single(AffectedTests.Of(affected, programs: false).Lacking);

        Assert.Equal(["lib.tests.test_cart.CartTests.test_own"], affected.Tests.Select(test => test.Qualified));
        Assert.Equal(
            ["tests.test_cart.CartTests.test_own", "tests.test_cart.CartTests.test_base"],
            new UnittestShards().OfProjects(new TestListing([new("tests.test_cart.CartTests.test_own", []), new("tests.test_cart.CartTests.test_base", []), new("tests.test_more.MoreTests.test_a", [])]), lack).Select(unit => unit.Name));
    }

    /// <summary>
    /// Changed files of no project, of a language whose tool was lacking, leave whole the legs whose project builds the language, or, of one whose type names no
    /// language, whose folder holds one, and no other, which is told so and chooses nothing, though the configuration has none such. It
    /// travels with the ask, to be asked where the leg runs. Red where each leaves every leg whole, or a solution at the root takes every file of another language for its own.
    /// </summary>
    [Theory]
    [InlineData("tools/a.c", "c", "native")]
    [InlineData("tools/a.cpp", "cpp", "native")]
    [InlineData("scripts/tools/a.py", "python", "other")]
    [InlineData("scripting/a.py", "python", "")]
    [InlineData("mobile/tools/a.py", "python", "")]
    [InlineData("tools/a.cs", "csharp", "desk")]
    public void ChangedFilesOfNoProject_LeaveWholeTheLegsThatMayRunWhatIsBuiltOnThem_AndNoOther(string path, string language, string whole)
    {
        var config = new HarnessConfig
        {
            Projects =
            [
                new ProjectConfig { Name = "native", Type = "cmake", Path = "." },
                new ProjectConfig { Name = "desk", Type = "dotnet", Path = "App.slnx" },
                new ProjectConfig { Name = "phone", Type = "dart", Path = "mobile" },
                new ProjectConfig { Name = "other", Type = "python", Path = "./scripts" },
            ],
            Legs = { ["native"] = Leg("native"), ["desk"] = Leg("desk"), ["phone"] = Leg("phone"), ["other"] = Leg("other") },
        };
        var said = new AffectedDoubt(GraphAffectedDoubts.Lacking, path, "nothing says what is built on it");
        var ask = Ask(AffectedAnswer.None with { Changes = [new ChangeAsked(path)], Doubts = [said], Unstated = [new AffectedUnstated(0, [path], [language])] });
        var carried = AffectedAsk.OfCarried(Convert.ToBase64String(ask.Carried()));

        Assert.Null(ask.Problem());
        Assert.True(ask.SelectsNothing);
        Assert.Equal(whole.Split(' ', StringSplitOptions.RemoveEmptyEntries), config.Legs.Where(leg => AffectedTests.WholeBy(AffectedRunners.OnLeg(carried, config, leg.Value)) is not null).Select(leg => leg.Key));
        Assert.All(config.Legs.Values, leg => Assert.Equal(said.Why, Assert.Single(AffectedRunners.OnLeg(carried, config, leg).Answer.Doubts).Why));
        Assert.NotNull((ask.Answer with { Unstated = [new AffectedUnstated(1, [path], [language])] }).Problem());

        static LegConfig Leg(string project) => new() { Os = "linux", Processor = "x64", Config = "debug", Project = project };
    }

    /// <summary>What was lacking travels to the machine that runs a leg, as the rest of the answer does, and one that does not say it is refused.</summary>
    [Fact]
    public void WhatWasLacking_TravelsWithTheAsk()
    {
        var ask = Ask(AffectedAnswer.None with { Lacking = [Lack("lib/pubspec.yaml", ["lib/a.dart"], [new GraphDeclaredType(null, ["A"], ["lib/a.dart"])], CodeTestFrameworks.Dart)] });

        var back = Assert.Single(AffectedAsk.OfCarried(Convert.ToBase64String(ask.Carried())).Answer.Lacking);

        Assert.Equal(("csharp in 'lib/pubspec.yaml'", "the SDK is not installed here: install it", "lib/pubspec.yaml"), (back.Of, back.Why, Assert.Single(back.Projects)));
        Assert.Equal(["lib/a.dart", "A", CodeTestFrameworks.Dart, "src/None.cs"], [.. back.Files, .. Assert.Single(back.Types).Types, .. back.Frameworks, Assert.Single(back.Changes).Path]);
        Assert.Null(back.Problem());
        Assert.NotNull((ask.Answer with { Lacking = [back with { Of = string.Empty }] }).Problem());
        Assert.NotNull((ask.Answer with { Lacking = [back with { Projects = [] }] }).Problem());
    }

    /// <summary>
    /// Every other test the graph knows travels with its answer - once for each type that runs it, never one a change
    /// reaches - so a test a run reports is found in the file that declares it.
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
        Assert.Equal([2, null], leg.Units.Select(unit => unit.Alike));
        Assert.Null(leg.Problem());
    }

    /// <summary>Only a unit of the listing is ever chosen, by itself: a unit a strategy answers that it did not list is passed over, and a test only such units hold is said.</summary>
    [Fact]
    public void OnlyAUnitOfTheListing_IsEverChosen()
    {
        var a = new TestUnit("A", []);
        var b = new TestUnit("B", []);
        var one = Test("One");
        var two = Test("Two");

        var leg = AffectedTests.Units(
            "unit",
            Ask(tests: [Reached(one, "src/One.cs"), Reached(two, "src/Two.cs")], known: ["A"]),
            Holds((one, [new TestUnit("A", []), b]), (two, [new TestUnit("B", [])])),
            new TestListing([a, b]));

        Assert.Equal(["B changes One src/One.cs"], leg.Units.Select(Said));
        Assert.False(leg.Whole);
        Assert.Equal([$"match at 'tests/Two.cs': no unit {Runner} listed holds the test 'Two'"], leg.Doubts.Select(doubt => doubt.Said));
    }

    /// <summary>
    /// A test the changes reach that no unit is told to hold is in none but the units told to hold no test the graph knows:
    /// each is named with why, and none runs for it, as a doubt adds no test - and none is named where
    /// every reached test is held, or is another leg's.
    /// </summary>
    [Fact]
    public void ATestNoUnitIsToldToHold_NamesTheUnitsNoKnownTestIsIn_AndRunsNone()
    {
        var a = new TestUnit("A", []);
        var b = new TestUnit("B", []);
        var made = new TestUnit("rows 1", []) { Together = "rows" };
        var other = new TestUnit("rows 2", []) { Together = "rows" };
        var one = Test("One");
        var two = Test("Two");
        var listing = new TestListing([made, a, b, other]);

        AffectedLeg Chosen(params AffectedTest[] reached)
            => AffectedTests.Units("unit", Ask(tests: [.. reached.Select(test => Reached(test, $"src/{test.Id}.cs"))], known: ["B", "rows 2"]), Holds((one, [a])), listing);

        var leg = Chosen(one, two);

        Assert.False(leg.Whole);
        Assert.Equal(["A changes One src/One.cs"], leg.Units.Select(Said));
        Assert.Equal([$"match at 'tests/Two.cs': no unit {Runner} listed holds the test 'Two'", Untold("'rows 1'")], leg.Doubts.Select(doubt => doubt.Said));
        Assert.Null(leg.Problem());

        Assert.Equal(["A"], Chosen(one).Names);
        Assert.Empty(Chosen(one).Doubts);
        Assert.Equal(["A"], Chosen(one, two with { Frameworks = [CodeTestFrameworks.Jest] }).Names);
        Assert.Equal(["A"], Chosen(one, two with { BuiltUntold = true }).Names);
    }

    /// <summary>
    /// A unit chosen for itself is said by the way that chose it, though one it runs in one process with was chosen first and
    /// brought it: only one no change comes to is said by its group's.
    /// </summary>
    [Fact]
    public void AUnitChosenForItself_IsSaidByItsOwnWay_NeverByItsGroups()
    {
        var a = new TestUnit("A", []) { Together = "A" };
        var b = new TestUnit("B", []) { Together = "A" };
        var c = new TestUnit("C", []) { Together = "A" };
        var one = Test("One");
        var two = Test("Two");

        var leg = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs"), Reached(two, "src/Two.cs")]), Holds((one, [a]), (two, [b])), new TestListing([a, b, c]));

        Assert.Equal([("A", "One"), ("B", "Two"), ("C", "One")], leg.Units.Select(unit => (unit.Name, Assert.Single(unit.Path).Id)));
        Assert.Equal(["src/Two.cs"], leg.Units[1].Changes.Select(change => change.Path));
    }

    /// <summary>A strategy that does not say which units hold a test tells none: each test the changes reach is said on its leg, and each unit is named, none run.</summary>
    [Fact]
    public void AStrategyThatDoesNotSay_HasEachTestReachedSaid()
    {
        var one = Test("One", CodeTestFrameworks.XUnit);

        var leg = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")]), new Silent(), new TestListing([new TestUnit("One", [])]));

        Assert.False(leg.Whole);
        Assert.Equal([$"match at 'tests/One.cs': no unit {Runner} listed holds the test 'One'", Untold("'One'")], leg.Doubts.Select(doubt => doubt.Said));
        Assert.Empty(leg.Names);
    }

    /// <summary>
    /// A test no unit holds is another leg's only where the graph names its frameworks, the runner names its own, and they
    /// share none: otherwise it may be this leg's, which its line says, naming the test. One a unit holds is chosen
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

        Assert.Equal((AffectedDoubtKinds.Match, "tests/One.cs", "One", false), (doubt.Kind, doubt.Path, doubt.Id, doubt.Unbounded));
        Assert.Equal((false, null), (leg.Whole, leg.WholeBecause));
        Assert.Empty(leg.Elsewhere);
        Assert.Empty(leg.Names);

        // Held, it is chosen, whatever it is of.
        var held = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")]), Holds(Words(runner), (one, [a])), new TestListing([a]));
        Assert.Equal(["A"], held.Names);
    }

    /// <summary>
    /// A test no unit holds whose files only projects kept whole hold, their own items leaving them out
    /// (<see cref="AffectedTest.BuiltUntold"/>), is built by none - the listing is what was built - so it leaves the leg as it
    /// is, which its line says; held, it is chosen as any test is; and one of a file a project's own
    /// items hold that no unit holds is said.
    /// </summary>
    [Fact]
    public void ATestNoUnitHolds_ThatOnlyProjectsKeptWholeHold_IsBuiltByNone()
    {
        var a = new TestUnit("A", []);
        var one = Test("One") with { BuiltUntold = true };
        var two = Test("Two") with { BuiltUntold = true };
        var three = Test("Three");

        var leg = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs"), Reached(two, "src/Two.cs")], known: ["A"]), Holds(), new TestListing([a]));

        Assert.Equal((false, null), (leg.Whole, leg.WholeBecause));
        Assert.Equal(["One", "Two"], leg.Unbuilt);
        Assert.Empty(leg.Doubts);
        Assert.Empty(leg.Names);
        Assert.Equal("its changes chose none of its 1 unit(s); no unit it lists holds the 2 test(s) only what is not seen builds: none is built", leg.Describe());
        Assert.Null(leg.Problem());

        var held = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")]), Holds((one, [a])), new TestListing([a]));
        Assert.Equal(["A"], held.Names);
        Assert.Empty(held.Unbuilt);

        var whole = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs"), Reached(three, "src/Three.cs")], known: ["A"]), Holds(), new TestListing([a]));
        Assert.False(whole.Whole);
        Assert.Equal([$"match at 'tests/Three.cs': no unit {Runner} listed holds the test 'Three'"], whole.Doubts.Select(doubt => doubt.Said));
        Assert.Equal(["One"], whole.Unbuilt);
    }

    /// <summary>
    /// A doubt of the ask that leaves what changed untold runs a leg whole, saying why, given no choice; one of a file is said,
    /// and leaves the leg's choice as it is.
    /// </summary>
    [Fact]
    public void AnUnboundedDoubt_LeavesTheLegWhole_AndOneOfAFileDoesNot()
    {
        var a = new TestUnit("A", []);
        var one = Test("One");
        var anywhere = new AffectedDoubt(GraphAffectedDoubts.Untold, string.Empty, "the agent could not be weighed") { Unbounded = true };
        var cart = new AffectedDoubt(GraphAffectedDoubts.Untold, Cart, "a side of it could not be read");

        var whole = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")], doubts: [cart, anywhere]), Holds((one, [a])), new TestListing([a, new TestUnit("B", [])]));

        Assert.Equal((true, "untold: the agent could not be weighed"), (whole.Whole, whole.WholeBecause));
        Assert.Equal([cart, anywhere], whole.Doubts);
        Assert.Empty(whole.Units);
        Assert.Empty(whole.Names);
        Assert.Null(whole.Problem());
        Assert.Same(anywhere, AffectedTests.WholeBy(Ask(doubts: [cart, anywhere])));
        Assert.Equal(whole.WholeBecause, AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")], doubts: [cart, anywhere]), Holds((one, [a])), null).WholeBecause);

        var bounded = AffectedTests.Units("unit", Ask(tests: [Reached(one, "src/One.cs")], doubts: [cart], known: ["B"]), Holds((one, [a])), new TestListing([a, new TestUnit("B", [])]));

        Assert.Equal((false, null), (bounded.Whole, bounded.WholeBecause));
        Assert.Equal(["A"], bounded.Names);
    }

    /// <summary>
    /// A leg no one strategy serves, and every leg of a run with no codebase graph, runs whole, saying why; an ask whose
    /// answer reaches nothing selects nothing, unless a unit is named for its item or a filter is written for it as a person
    /// wrote it, which always run.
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
            (true, true, false, false),
            (AffectedAnswer.None.ReachesNothing, Ask().SelectsNothing, new AffectedAsk("item-1", "cart", [named], AffectedAnswer.None).SelectsNothing, (Ask() with { Filters = ["Smoke*"] }).SelectsNothing));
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
            [new AffectedNamed("Shop.CartTests", AffectedNamers.Plan), new AffectedNamed("Shop.BoxTests", AffectedNamers.Review)],
            AffectedAnswer.None with
            {
                Tests = [Reached(test, "src/Cart.cpp")],
                Doubts = [new AffectedDoubt(GraphAffectedDoubts.Untold, "src/Cart.cpp", "a side of it could not be read")],
                Untested = [new AffectedUntested(new ChangeAsked("src/Print.cpp") { Id = "cpp:print()" }, [new AffectedStep("cpp:report()", "report", "calls print")])],
                Changes = [new ChangeAsked("src/Cart.cpp"), new ChangeAsked("src/Print.cpp") { Id = "cpp:print()" }],
            })
        {
            Unheld = [new AffectedUnheld("the fold's before could not be kept") { Fold = "fold-1" }],
        };
        var path = temp.Combine("ask.json");

        JsonStateFile.Write(fileSystem, path, ask, TestContext.Current.CancellationToken);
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

        Assert.Null(new AffectedDoubt(GraphAffectedDoubts.Untold, Cart, "why").Problem());
        Assert.Equal(
            $"a doubt is of the kind 'form', which is none of {string.Join(", ", AffectedDoubtKinds.All)}",
            new AffectedDoubt("form", Cart, "why") { Unbounded = true }.Problem());
        Assert.Equal("leg 'unit' says it runs whole and not why, or why and not that it does", new AffectedLeg("unit", 1, [], [], true).Problem());
        Assert.Equal("leg 'unit' says its newest visit was given -1 units", new AffectedLeg("unit", 1, [a], [], false) { Newest = -1 }.Problem());
        Assert.Equal("leg 'unit' chooses the unit 'A' twice", new AffectedLeg("unit", 1, [a, a], [], false).Problem());
        Assert.Equal("leg 'unit' chooses a unit it says nothing of", new AffectedLeg("unit", 1, [null!], [], false).Problem());
        Assert.Equal("the unit 'A' says it was chosen and not every list of what chose it", new AffectedLeg("unit", 1, [a with { Changes = null! }], [], false).Problem());
        Assert.Equal(
            "the doubt untold says not where it is",
            new AffectedLeg("unit", 1, [], [new AffectedDoubt(GraphAffectedDoubts.Untold, null!, "why")], false).Problem());
        Assert.Equal("the unit 'A' comes from 'plan', which is none of changes, named, kept, again, asked, filter", (a with { Source = "plan" }).Problem());
        Assert.Equal("the unit 'A' says 1 units are of its name, and it says so of two or more alone", (a with { Alike = 1 }).Problem());
        Assert.Null((a with { Alike = 2 }).Problem());
        Assert.Equal("leg 'unit' says of a name named for its item that is empty", new AffectedLeg("unit", 1, [], [], false) { Untold = [new(" ", "why")] }.Problem());
        Assert.Equal(
            "leg 'unit' says of a name named for its item that it is not known whether its runner lists it, and not why",
            new AffectedLeg("unit", 1, [], [], false) { Untold = [new("A", " ")] }.Problem());
        Assert.Equal(
            "leg 'unit' says both that its runner lists nothing for 'A' and that it is not known",
            new AffectedLeg("unit", 1, [], [], false) { Unlisted = ["A"], Untold = [new("A", "why")] }.Problem());
        Assert.Equal("it names the unit 'A' twice", (Ask() with { Named = [new("A", AffectedNamers.Plan), new("A", AffectedNamers.Review)] }).Problem());
        Assert.Equal("it gives a filter as written that is empty, or spaces alone, or not its list of them", (Ask() with { Filters = [" "] }).Problem());
        Assert.Equal("it gives a filter as written that is empty, or spaces alone, or not its list of them", (Ask() with { Filters = null! }).Problem());
        Assert.Null((Ask() with { Filters = ["Smoke*"] }).Problem());
        Assert.Equal("its schema is 2, and this build reads 1", (Ask() with { Schema = 2 }).Problem());
        Assert.Equal("it says not which other tests the graph knows", Ask(AffectedAnswer.None with { Known = null! }).Problem());
        Assert.Equal("the test 'Two' names no file", Ask(AffectedAnswer.None with { Known = [Test("Two") with { Path = " " }] }).Problem());
        Assert.Equal(
            "it holds the test 'One' twice",
            Ask(tests: [Reached(Test("One"), "src/One.cs"), Reached(Test("One"), "src/Two.cs")]).Problem());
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
            Before = [Core.Build.FileBefore.Of("CMakeLists.txt", "project(a)\n"u8.ToArray()), new("new.c", false, null), new("held.bin", true, null, "it is no text")],
        };

        Assert.Equivalent(ask, AffectedAsk.OfCarried(Convert.ToBase64String(ask.Carried())), strict: true);

        var unread = Assert.Throws<HarnessException>(() => AffectedAsk.OfCarried("not base64!"));
        var wrong = Assert.Throws<HarnessException>(() => AffectedAsk.OfCarried(Convert.ToBase64String((ask with { Schema = 2 }).Carried())));

        Assert.Equal((HarnessExit.UsageError, HarnessExit.UsageError), (unread.ExitCode, wrong.ExitCode));
        Assert.StartsWith("--affected-ask carries no work item's ask this build reads, so no test was run: ", unread.Message, StringComparison.Ordinal);
        Assert.Equal("--affected-ask carries no work item's ask this build reads, so no test was run: its schema is 2, and this build reads 1.", wrong.Message);
    }

    /// <summary>
    /// Each unit named for the item is found as it is written in the leg's own listing - a unit's name, or a name a unit's
    /// tests are listed by - and the unit it is found in joins the choice with the units it must run in one process with; a
    /// name the listing holds neither way is said, and runs nowhere: never given to the runner as its filter or read as a
    /// pattern, so one that would match as a pattern or as a part of a name chooses nothing. On a leg run whole each name is
    /// found in what its whole run runs; where nothing was listed, each is not known, and why.
    /// </summary>
    [Fact]
    public void EachUnitNamedForTheItem_IsFoundAsItIsWrittenInTheListing_NeverReadAsAPattern()
    {
        var a = new TestUnit("A", []);
        var b = new TestUnit("B", []) { Together = "fixture" };
        var c = new TestUnit("C", []) { Together = "fixture" };
        var d = new TestUnit("D", [new ListedTest("D.adds", "D.adds") { Alone = "D.adds" }, new ListedTest("D.drops", "D.drops") { Alone = "D.drops" }]);
        var listing = new TestListing([a, b, c, d]);
        var strategy = Holds((Test("A"), [a]));
        AffectedAsk Naming(params string[] names) => Ask(tests: [Reached(Test("A"), "src/A.cs")], known: ["B", "C", "D"]) with { Named = [.. names.Select(name => new AffectedNamed(name, AffectedNamers.Plan))] };

        var several = AffectedTests.Units("unit", Naming("B", "D.drops", "Gone", "B*", "D.add"), strategy, listing);

        Assert.Equal(
            [("A", AffectedSources.Changes), ("B", AffectedSources.Named), ("C", AffectedSources.Named), ("D", AffectedSources.Named)],
            several.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal(["Gone", "B*", "D.add"], several.Unlisted);
        Assert.Empty(several.Untold);
        Assert.Equal([("B", "B"), ("D.drops", "D")], several.NamedUnits.Select(named => (named.Unit, string.Join(", ", named.Chose))));
        Assert.Equal((false, null), (several.Whole, several.WholeBecause));
        Assert.Equal(["A", "B", "C", "D"], AffectedTests.Dealt(several, listing).Select(unit => unit.Name));
        Assert.Equal(["D.drops"], AffectedTests.Dealt(several, listing)[^1].Names);
        Assert.Equal(
            "its changes chose 4 of its 4 unit(s), 3 of them named for it; it lists no unit and no test named 'Gone', 'B*', 'D.add', named for it, and a name is taken only as its listing names it",
            several.Describe());

        // Whole before it is listed, by its ask alone: each name is found in what its whole run runs, or in nothing listed.
        var whole = AffectedAsk.NoGraph("item-1", "cart", [new AffectedNamed("B", AffectedNamers.Plan), new AffectedNamed("Gone", AffectedNamers.Review)], "the run graphs no codebase");
        var listed = AffectedTests.Units("unit", whole, strategy, listing);
        var unlisted = AffectedTests.Units("unit", whole, strategy, listing: null);

        Assert.True(listed.Whole);
        Assert.Equal(["Gone"], listed.Unlisted);
        Assert.Empty(listed.Untold);
        Assert.Equal([("B", "B")], listed.NamedUnits.Select(named => (named.Unit, string.Join(", ", named.Chose))));
        Assert.Empty(unlisted.Unlisted);
        Assert.Equal([new AffectedUntold("B", "nothing its runner listed was there to find it in"), new AffectedUntold("Gone", "nothing its runner listed was there to find it in")], unlisted.Untold);
        Assert.Equal(
            "Leg 'unit' is given no listing, and its ask alone does not leave it whole. (Parameter 'listing')",
            Assert.Throws<ArgumentException>(() => AffectedTests.Units("unit", Naming("B"), strategy, null)).Message);
    }

    /// <summary>
    /// Of a class whose runner can be given a test alone, the tests a change reaches run, a theory's every row, with those
    /// named for the item; all of it runs where it is named by its own name, where its runner is given no less, where one is
    /// not to be given alone and where it lists none by the name the graph knows - each said, with how many units. What runs
    /// is what is dealt, and what is kept chooses the same again.
    /// </summary>
    [Theory]
    [InlineData("Adds", "", null, "Cart.Adds", 2, "1 of its 2 unit(s), running 2 of its 6 test(s)")]
    [InlineData("Adds", "Cart.Drops", null, "Cart.Adds,Cart.Drops", 3, "1 of its 2 unit(s), running 3 of its 6 test(s)")]
    [InlineData("Adds", "Cart", null, null, 4, "1 of its 2 unit(s), running 4 of its 6 test(s); 1 unit(s) whole, for some of the tests alone: it was named whole")]
    [InlineData("Adds,Fixed", "", null, null, 4, "1 of its 2 unit(s), running 4 of its 6 test(s); 1 unit(s) whole, for some of the tests alone: its runner cannot be given that test alone by a name it reads as written")]
    [InlineData("Adds,Gone", "", null, null, 4, "1 of its 2 unit(s), running 4 of its 6 test(s); 1 unit(s) whole, for some of the tests alone: it lists no test by the name 'Cart.Gone', which it is to run")]
    [InlineData("Adds", "", "it is given files", null, 4, "1 of its 2 unit(s), running 4 of its 6 test(s); 1 unit(s) whole, for some of the tests alone: it is given files")]
    [InlineData("Adds,Drops,Fixed", "", null, null, 4, "1 of its 2 unit(s), running 4 of its 6 test(s); 1 unit(s) whole, for some of the tests alone: its runner cannot be given that test alone by a name it reads as written")]
    public void OfAClass_TheReachedTestsRunAlone_AndAllOfItOnlyWhereThatIsSaid(string reached, string named, string? takesWhole, string? only, int runs, string said)
    {
        static ListedTest Alone(string name) => new(name, "class") { Alone = name };

        var cart = new TestUnit("Cart", [Alone("Cart.Adds"), Alone("Cart.Drops"), Alone("Cart.Adds"), new("Cart.Fixed", "class")]);
        var listing = new TestListing([cart, new TestUnit("Box", [Alone("Box.Fills"), Alone("Box.Empties")])]);
        var tests = Words(reached).Select(name => Test($"id:{name}") with { Name = name }).ToList();
        var strategy = Holds([.. tests.Select(test => (test, new[] { cart }))]) with { TakesWhole = takesWhole };
        var ask = Ask([.. tests.Select(test => Reached(test, "src/Cart.cs"))]) with { Named = [.. Words(named).Select(name => new AffectedNamed(name, "a plan"))] };

        var affected = AffectedTests.Units("unit", ask, strategy, listing);
        var unit = Assert.Single(affected.Units);

        Assert.Equal((only, only is null ? null : runs), (unit.Only is null ? null : string.Join(',', unit.Only), unit.Runs));
        Assert.Equal((runs, (string?)null), (affected.ChosenTests, unit.Problem()));
        Assert.StartsWith($"its changes chose {said}", affected.Describe(), StringComparison.Ordinal);

        var dealt = Assert.Single(AffectedTests.Dealt(affected, listing));
        Assert.Equal((only is not null, runs), (dealt.Part, dealt.Tests.Count));

        // Kept by the names it says, and chosen again of the listing by them.
        var again = Assert.Single(AffectedTests.Kept("unit", new AffectedTogether(unit.Naming, []), strategy with { TakesWhole = null }, listing).Units);
        Assert.Equal(unit.Only, again.Only);
    }

    /// <summary>
    /// Two visits' choices of one class are joined to what either ran, never smaller, and it says which test a report names
    /// it ran: a case by its method, and any that is named by a title, which may be of any.
    /// </summary>
    [Fact]
    public void TwoPartsOfAClass_AreJoined_AndSayWhichTestTheyRun()
    {
        AffectedUnit Part(int? runs, params string[]? only) => new("Cart", AffectedSources.Changes, [], [], []) { Holds = 9, Only = only, Runs = runs };

        var joined = Part(2, "Cart.Adds").With(Part(1, "Cart.Drops"));

        Assert.Equal(["Cart.Adds", "Cart.Drops"], joined.Only!);
        Assert.Null(joined.Runs);
        Assert.Equal(2, Part(2, "Cart.Adds").With(Part(2, "Cart.Adds")).Runs);
        Assert.Equal(3, Part(2, "Cart.Adds").With(Part(3, "Cart.Adds", "Cart.Drops")).Runs);
        Assert.Null(Part(2, "Cart.Adds").With(Part(null, null)).Only);
        Assert.Null(Part(null, null).With(Part(2, "Cart.Adds")).Only);
        Assert.Equal(
            [true, true, false, false, true],
            new[] { "Cart.Adds", "Cart.Adds(count: 2)", "Cart.AddsMore", "Cart.Drops", "adds a thing" }.Select(Part(2, "Cart.Adds").RunsTest));
        Assert.True(Part(null, null).RunsTest("Cart.Drops"));
        Assert.Equal(
            ["the unit 'Cart' is run in part, and names no test of it, or one that is empty", "the unit 'Cart' says how many of its tests run and not which"],
            new[] { Part(1, []), Part(1, null) }.Select(unit => unit.Problem()));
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

    /// <summary><paramref name="test"/> as the changes at <paramref name="changes"/> reach it.</summary>
    private static AffectedReach Reached(AffectedTest test, params string[] changes)
        => new(test, [.. changes.Select(path => new ChangeAsked(path))], [new AffectedStep(test.Id, test.Id, "changed")]);

    /// <summary>An item's ask of what is given.</summary>
    private static AffectedAsk Ask(AffectedAnswer answer) => new("item-1", "cart", [], answer);

    /// <summary>
    /// An item's ask of the tests and doubts given, its graph knowing besides a test of each unit
    /// <paramref name="known"/> names (<see cref="Known"/>).
    /// </summary>
    private static AffectedAsk Ask(
        IReadOnlyList<AffectedReach>? tests = null,
        IReadOnlyList<AffectedDoubt>? doubts = null,
        IReadOnlyList<string>? known = null)
        => Ask(AffectedAnswer.None with { Tests = tests ?? [], Doubts = doubts ?? [], Known = [.. (known ?? []).Select(Known)] });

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

    /// <summary>What a leg says of the units <paramref name="units"/>, told to hold no test the graph knows, which it names and chooses none of.</summary>
    private static string Untold(string units)
        => $"match: which tests these hold cannot be told, so none is chosen for it: {units} - {UntoldAsk.NoneKnown}; one named for the item runs";

    private static IReadOnlyList<string> Words(string text) => text.Length == 0 ? [] : text.Split(',');

    private static string Said(AffectedUnit unit) => $"{unit.Name} {unit.Source} {string.Join(',', unit.Tests)} {string.Join(',', unit.Changes.Select(change => change.Path))}";

    private static IReadOnlyList<string> Said(IEnumerable<AffectedStep> path) => [.. path.Select(step => $"{step.Name} {step.Said}")];

    /// <summary>A strategy of the test's own: it says which units hold a test as it is told, counting each question.</summary>
    private sealed record Told(Func<TestListing, AffectedTest, IEnumerable<TestUnit>> Answer) : ITestShardStrategy
    {
        /// <summary>How many tests it was asked of.</summary>
        public int Asked { get; private set; }

        public string Runner => AffectedTestsTests.Runner;

        public string? TakesWhole { get; init; }

        public string? NameIn(TestUnit unit, AffectedTest test) => $"{unit.Name}.{test.Name}";

        public IReadOnlyList<string> Frameworks { get; init; } = [];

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


        public string? TakesWhole => null;

        public bool Matches(SplitTests tests) => false;

        public bool Reads(string program) => false;

        public string? Problem(SplitTests tests) => null;

        public Task<TestListing> ListAsync(SplitTests tests, CancellationToken cancellationToken) => throw new NotSupportedException("Nothing is listed here.");

        public IReadOnlyList<ShardRun> Give(SplitTests tests, TestListing listing, IReadOnlyList<TestUnit> units, Func<ShardRun> next) => throw new NotSupportedException("Nothing is given here.");

        public IEnumerable<string> ListedAs(ReportedTest test) => [];
    }
}
