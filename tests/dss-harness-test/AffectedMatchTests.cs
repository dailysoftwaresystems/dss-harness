using DssHarness.Core.Codebase;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Each rule a strategy says which of its units hold a test by (<see cref="ITestShardStrategy.Holding"/>), where the forms of
/// a name or a path its fixture does not hold are told apart: a unit's file from where the tests start, the cases a
/// runner makes of a test, a class of the same name elsewhere, the names a .NET runner prints of a type. Every strategy over
/// its runner's real listing is <see cref="AffectedStrategyTests"/>'.
/// </summary>
public sealed class AffectedMatchTests
{
    /// <summary>
    /// A unit's file holds a test's file the graph names from the tree's root as the folder its tests start in says: below
    /// it, that file alone; outside it, none; where it is not known, each file whose path ends with the unit's - more, never
    /// fewer.
    /// </summary>
    [Fact]
    public void AUnitsFile_HoldsATestsFile_AsTheFolderItsTestsStartInSays()
    {
        Assert.Equal(["web/sub/a.test.js", "sub/a.test.js", "a.test.js"], SourceFiles.Holders("web/sub/a.test.js", startsIn: null));
        Assert.Equal(["web/sub/a.test.js"], SourceFiles.Holders("web/sub/a.test.js", startsIn: string.Empty));
        Assert.Equal(["sub/a.test.js"], SourceFiles.Holders("web/sub/a.test.js", startsIn: "web"));
        Assert.Empty(SourceFiles.Holders("web/sub/a.test.js", startsIn: "we"));
        Assert.Empty(SourceFiles.Holders("app/a.test.js", startsIn: "web"));

        var units = new[] { "a.test.js", "sub/a.test.js", "b.test.js" }.Select(name => new TestUnit(name, []) { Source = name }).ToList();
        var test = Test("sub/a.test.js", [CodeTestFrameworks.Jest]);

        Assert.Equal(["a.test.js", "sub/a.test.js"], Held(new JestShards(), new TestListing(units), test));
        Assert.Equal(["sub/a.test.js"], Held(new JestShards(), new TestListing(units) { StartsIn = string.Empty }, test));
        Assert.Equal(["sub/a.test.js"], Held(new JestShards(), new TestListing(units) { StartsIn = "web" }, test with { Path = "web/sub/a.test.js" }));
        Assert.Empty(Held(new JestShards(), new TestListing(units) { StartsIn = "web" }, test));

        // A test a type runs is held by the files that declare the type, not by its own.
        Assert.Equal(["b.test.js"], Held(new VitestShards(), new TestListing(units) { StartsIn = string.Empty }, test with { Files = ["b.test.js"] }));
    }

    /// <summary>
    /// A GoogleTest test is the unit of its suite's and its own name; each case a runner makes of one - typed, parameterised,
    /// with an instantiation's prefix - is every unit whose name splits, at its first dot, into a suite part and a test part
    /// that are its; and one whose suite's name code makes is held by none.
    /// </summary>
    [Fact]
    public void AGoogleTestCase_IsEveryUnitItsRunnerMakesOfIt()
    {
        // Every name GoogleTest 1.18.0 was measured to list (ShardProjects.GoogleTest), and two more a prefix would mistake.
        var listing = new TestListing([.. ShardProjects.GoogleTest.Units.Append("Mine/TypedP/0.Holds").Append("Typed/0.HoldsMore").Select(name => new TestUnit(name, []))]);
        var strategy = new GoogleTestShards();

        Assert.Equal(["Math.Adds"], Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = ["Math"], Name = "Adds" }));
        Assert.Equal(["Typed/0.Holds", "Typed/1.Holds"], Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = ["Typed"], Name = "Holds", Cases = true }));
        Assert.Equal(
            [
                "Both_/ByValue.IsPositive/0", "ByValue.IsPositive/0", "Custom/ByValue.IsPositive/case0", "Named/ByValue.IsPositive/3",
                "Named/ByValue.IsPositive/4", "Some/ByValue.IsPositive/0", "Some/ByValue.IsPositive/1",
            ],
            Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = ["ByValue"], Name = "IsPositive", Cases = true }));
        Assert.Equal(["Combine/Combined.Holds/0", "Combine/Combined.Holds/1"], Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = ["Combined"], Name = "Holds", Cases = true }));
        Assert.Equal(["Mine/TypedP/0.Holds"], Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = ["TypedP"], Name = "Holds", Cases = true }));
        Assert.Equal(["Mine/TypedP/0.Shrinks", "Mine/TypedP/1.Shrinks"], Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = ["TypedP"], Name = "Shrinks", Cases = true }));
        Assert.Empty(Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = ["Typed"], Name = "Holds" }));
        Assert.Empty(Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = [null], Name = "Holds", Cases = true }));
    }

    /// <summary>
    /// A Catch2 test case is the unit of its name; each case Catch2 lists of a template test case, <c>name - type</c>, is the
    /// template's; and one whose name code makes is held by none.
    /// </summary>
    [Fact]
    public void ACatch2TemplateTestCase_IsEveryCaseCatch2ListsOfIt()
    {
        var listing = new TestListing([.. new[] { "sums", "sums - int", "sums - float", "sums more - int", "adds" }.Select(name => new TestUnit(name, []))]);
        var strategy = new Catch2Shards();

        Assert.Equal(["sums"], Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.Catch2]) with { Name = "sums" }));
        Assert.Equal(["sums - float", "sums - int"], Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.Catch2]) with { Name = "sums", Cases = true }));
        Assert.Empty(Held(strategy, listing, Test("units.cpp", [CodeTestFrameworks.Catch2]) with { Name = null }));
    }

    /// <summary>
    /// A PHPUnit class is the unit of its name after its namespace whose file declares it, where the listing names files;
    /// where it names none, every class of the name - more, never fewer.
    /// </summary>
    [Fact]
    public void APhpUnitClass_IsTheUnitOfItsNameAndItsFile()
    {
        var units = new[] { ("App\\A\\CartTest", "tests/A/CartTest.php"), ("App\\B\\CartTest", "tests/B/CartTest.php"), ("CartTestMore", "tests/CartTestMore.php") }
            .Select(unit => new TestUnit(unit.Item1, []) { Source = unit.Item2 })
            .ToList();
        var test = Test("tests/A/CartTest.php", [CodeTestFrameworks.PhpUnit]) with { Types = ["CartTest"], Files = ["tests/A/CartTest.php"] };
        var strategy = new PhpUnitShards();

        Assert.Equal(["App\\A\\CartTest"], Held(strategy, new TestListing(units) { StartsIn = string.Empty }, test));
        Assert.Equal(["App\\A\\CartTest", "App\\B\\CartTest"], Held(strategy, new TestListing([.. units.Select(unit => unit with { Source = null })]), test));
        Assert.Empty(Held(strategy, new TestListing(units), test with { Types = [] }));
    }

    /// <summary>
    /// A .NET class is the unit of its namespace's name and a dot, then its own after the names of the types around it, each
    /// after a <c>+</c>; one of no namespace is its name alone. One the listing holds run with arguments - a generic class,
    /// by the types it is given, an NUnit fixture, by its values - is every unit of it, whatever they hold, as NUnit prints
    /// each and as reflection does; a class of another name, or of another count of types, is none.
    /// </summary>
    [Fact]
    public void ADotnetClass_IsTheUnitOfTheNameItsRunnerPrints()
    {
        var listing = new TestListing([.. new[] { "Alpha.Outer", "Alpha.Outer+Inner", "Global", "Alpha.Based`1" }.Select(name => new TestUnit(name, []))]);
        var test = Test("T/Alpha.cs", [CodeTestFrameworks.XUnit]);

        foreach (var strategy in new ITestShardStrategy[] { new VstestShards(), new TestingPlatformShards(), new XunitShards() })
        {
            Assert.Equal(["Alpha.Outer"], Held(strategy, listing, test with { Scope = "Alpha", Types = ["Outer"] }));
            Assert.Equal(["Alpha.Outer+Inner"], Held(strategy, listing, test with { Scope = "Alpha", Types = ["Outer", "Inner"] }));
            Assert.Equal(["Global"], Held(strategy, listing, test with { Types = ["Global"] }));
            Assert.Equal(["Alpha.Based`1"], Held(strategy, listing, test with { Scope = "Alpha", Types = ["Based`1"] }));
            Assert.Empty(Held(strategy, listing, test with { Scope = "Alpha", Types = ["Based`2"] }));
            Assert.Empty(Held(strategy, listing, test with { Scope = "Alpha" }));

            var fixture = test with { Scope = "Ns", Types = ["Cart"] };
            var given = new TestListing([new TestUnit("Ns.Cart", []), new TestUnit("Ns.Cart(\"eu\")", []), new TestUnit("Ns.Carts(1)", [])]);

            Assert.Equal(["Ns.Cart", "Ns.Cart(\"eu\")"], Held(strategy, given, fixture));

            string[] generic =
            [
                "Ns.Cart<Int32>", "Ns.Cart<List<Int32>>(\"a<b, c.d+e\")", "Ns.Cart`1[[System.Int32, System.Private.CoreLib]]", "Ns.Cart<Int32,String>",
                "Ns.Cart<Int32[,]>", "Ns.Cart<Dictionary<Int32,String>,Int32>(1,2)", "Ns.Outer<Int32>+Cart<String>(null)", "Ns.Outer<Int32>+Line",
            ];
            var made = new TestListing([.. generic.Select(name => new TestUnit(name, []))]);

            Assert.Empty(Held(strategy, made, fixture));
            Assert.Equal(["Ns.Cart<Int32>", "Ns.Cart<Int32[,]>", "Ns.Cart<List<Int32>>(\"a<b, c.d+e\")", "Ns.Cart`1[[System.Int32, System.Private.CoreLib]]"], Held(strategy, made, fixture with { Types = ["Cart`1"] }));
            Assert.Equal(["Ns.Cart<Dictionary<Int32,String>,Int32>(1,2)", "Ns.Cart<Int32,String>"], Held(strategy, made, fixture with { Types = ["Cart`2"] }));
            Assert.Equal(["Ns.Outer<Int32>+Cart<String>(null)"], Held(strategy, made, fixture with { Types = ["Outer`1", "Cart`1"] }));
            Assert.Equal(["Ns.Outer<Int32>+Line"], Held(strategy, made, fixture with { Types = ["Outer`1", "Line"] }));
        }
    }

    /// <summary>
    /// A fixture NUnit runs under a name its source gives it is listed by that name in the class's place, so it is held by no
    /// class: a change that reaches an NUnit test of its namespace runs it beside what it chose, and a case whose own name
    /// holds a dot where it reaches its class; never a unit of a class the graph knows, of another namespace, or for a test
    /// of a framework that lists a class by its own name alone.
    /// </summary>
    [Fact]
    public void AnNUnitFixtureOfANameOfItsOwn_MayHoldATestOfItsNamespace()
    {
        var names = new[] { "Ns.Cart(\"eu\")", "Ns.the 1.5 rounds", "Ns.Cart.1", "Ns.Order", "Ns.Order.2", "Other.the last" };
        var listing = new TestListing([.. names.Select(name => new TestUnit(name, []))]);
        var cart = Test("T/Cart.cs", [CodeTestFrameworks.NUnit]) with { Scope = "Ns", Types = ["Cart"] };
        var order = cart with { Types = ["Order"] };

        foreach (var strategy in new ITestShardStrategy[] { new VstestShards(), new TestingPlatformShards(), new XunitShards() })
        {
            IReadOnlyList<string> MayHold(AffectedTest reached) => [.. strategy.MayHold(listing, new UntoldAsk([reached], [], [cart, order])).Select(one => one.Unit.Name)];

            Assert.Equal(["Ns.the 1.5 rounds", "Ns.Cart.1"], MayHold(cart));
            Assert.Equal(["Ns.the 1.5 rounds", "Ns.Order.2"], MayHold(order));
            Assert.Empty(MayHold(cart with { Frameworks = [CodeTestFrameworks.XUnit] }));
            Assert.Empty(MayHold(cart with { Frameworks = [CodeTestFrameworks.MSTest] }));
        }
    }

    /// <summary>
    /// A test named whole that no unit is of is in none a strategy lists by names the graph says whole - a file, a class, a
    /// node id - so nothing runs for it; one whose class or name code makes may be in each unit no known test is in.
    /// </summary>
    [Fact]
    public void ATestNamedWholeThatIsNotListed_RunsNothing_AndOneCodeNamesRunsTheUnitsNoKnownTestIsIn()
    {
        var files = new TestListing([new TestUnit("a.test.js", []) { Source = "a.test.js" }]) { StartsIn = string.Empty };
        var gone = Test("gone.test.js", [CodeTestFrameworks.Jest]);

        Assert.Empty(new JestShards().MayHold(files, new UntoldAsk([gone], [gone], [])));

        var ids = new TestListing([.. new[] { "t.py::test_a", "t.py::Made::test_x" }.Select(name => new TestUnit(name, []) { Source = "t.py" })]) { StartsIn = string.Empty };
        var known = Test("t.py", [CodeTestFrameworks.Pytest]) with { Name = "test_a" };
        var made = known with { Name = "test_x", Types = ["Inner"], Groups = [null] };
        var pytest = new PytestShards();

        Assert.Empty(pytest.MayHold(ids, new UntoldAsk([known], [known with { Name = "test_gone" }], [])));
        Assert.Equal(["t.py::Made::test_x"], pytest.MayHold(ids, new UntoldAsk([made], [made], [known])).Select(one => one.Unit.Name));
        Assert.Equal(["t.py::Made::test_x"], pytest.MayHold(ids, new UntoldAsk([known], [], [], Collects: true)).Select(one => one.Unit.Name));

        var dotted = new TestListing([.. new[] { "t.Cases.test_a", "t.make.<locals>.Made.test_x" }.Select(name => new TestUnit(name, []))]) { StartsIn = string.Empty };
        var held = known with { Types = ["Cases"], Frameworks = [CodeTestFrameworks.Unittest] };
        var unittest = new UnittestShards();

        Assert.Empty(unittest.MayHold(dotted, new UntoldAsk([held], [held with { Name = "test_gone" }], [])));
        Assert.Equal(["t.make.<locals>.Made.test_x"], unittest.MayHold(dotted, new UntoldAsk([made], [made], [held])).Select(one => one.Unit.Name));

        var classes = new TestListing([.. new[] { "Shop\\CartTest", "Shop\\MadeTest" }.Select(name => new TestUnit(name, []))]);
        var php = Test("CartTest.php", [CodeTestFrameworks.PhpUnit]) with { Types = ["CartTest"] };
        var phpunit = new PhpUnitShards();

        Assert.Empty(phpunit.MayHold(classes, new UntoldAsk([php], [php with { Types = ["GoneTest"] }], [])));
        Assert.Equal(["Shop\\MadeTest"], phpunit.MayHold(classes, new UntoldAsk([php], [php with { Types = [] }], [])).Select(one => one.Unit.Name));
    }

    /// <summary>Asking which units may hold a test none is told to hold is linear in the units, their names and the tests the graph knows.</summary>
    /// <param name="kind">The strategy, and what grows.</param>
    [Theory]
    [InlineData("jasmine")]
    [InlineData("nunit")]
    [InlineData("nunit, one name")]
    [InlineData("files")]
    public void AskingWhichUnitsMayHoldATest_IsLinear(string kind)
    {
        LinearWork.Holds(
            size =>
            {
                var many = Many("jasmine", size);
                var titled = Test("a.js", []) with { Name = null };
                var nunit = Test("Cart.cs", [CodeTestFrameworks.NUnit]) with { Scope = "Ns", Types = ["Cart"] };
                var numbers = Enumerable.Range(0, size);
                var (strategy, listing, ask, expected) = kind switch
                {
                    "jasmine" => (many.Strategy, many.Listing, new UntoldAsk([titled], [titled], [.. many.Tests.Skip(1)]), 1),
                    "nunit" => (
                        (ITestShardStrategy)new VstestShards(),
                        new TestListing([.. numbers.Select(at => new TestUnit($"Ns.named {Suite(at)}", []))]),
                        new UntoldAsk([nunit], [], [.. numbers.Select(at => nunit with { Types = [Suite(at)] })]),
                        size),
                    "nunit, one name" => (
                        (ITestShardStrategy)new VstestShards(),
                        new TestListing([new TestUnit($"Ns{string.Concat(Enumerable.Repeat(".ab", size))}", [])]),
                        new UntoldAsk([nunit], [], []),
                        1),
                    _ => ((ITestShardStrategy)new ConfiguredShardStrategy(), new TestListing([.. numbers.Select(at => new TestUnit(Suite(at), []))]), new UntoldAsk([titled], [], []), size),
                };

                return () => Assert.Equal(expected, strategy.MayHold(listing, ask).Count());
            },
            100,
            kind);
    }

    /// <summary>
    /// ctest's entries run programs, and nothing says which test an entry whose program no strategy lists runs, whatever its
    /// name: none is chosen for a test the changes reach, which is said, and the leg is not run whole for it.
    /// </summary>
    [Fact]
    public void ACtestLeg_ChoosesNoEntryWhoseProgramNoStrategyLists_AndSaysTheTest()
    {
        var strategy = new CtestShards();
        var listing = new TestListing([new TestUnit("Math.Adds", []), new TestUnit("size", [])]);
        var test = Test("units.cpp", [CodeTestFrameworks.GoogleTest]) with { Groups = ["Math"], Name = "Adds" };

        var chose = AffectedTests.Units("unit", new AffectedAsk("item-1", "size", [], AffectedAnswer.None with { ProgramsAsked = true, Tests = [new AffectedReach(test, [], [])] }), strategy, listing);

        Assert.False(chose.Whole);
        Assert.Empty(chose.Units);
        Assert.Contains(
            (AffectedDoubtKinds.Match, "units.cpp", $"no unit {strategy.Runner} listed holds the test 'test'"),
            chose.Doubts.Select(doubt => (doubt.Kind, doubt.Path, doubt.Why)));
        Assert.Empty(chose.Elsewhere);
    }

    /// <summary>
    /// Asking a strategy which of its units hold each test a change reaches is linear in the units and the tests, never their
    /// product: its index of the listing is made once, and each test finds its own units through it - in a suite, under
    /// titles, in a file, under any suite, in one of many modules that share a class and a name, or in the suite of one of
    /// many programs made one listing that share a name.
    /// </summary>
    /// <param name="kind">The strategy, and how its tests are named.</param>
    [Theory]
    [InlineData("doctest")]
    [InlineData("doctest, programs of one name")]
    [InlineData("boost")]
    [InlineData("boost, any suite")]
    [InlineData("jasmine")]
    [InlineData("unittest")]
    [InlineData("unittest, modules of one class")]
    [InlineData("mocha")]
    [InlineData("pytest")]
    public void AskingWhichUnitsHoldEachTest_IsLinear(string kind)
    {
        LinearWork.Holds(
            size =>
            {
                var (strategy, listing, tests) = Many(kind, size);

                return () => Assert.Equal(size, tests.Sum(test => strategy.Holding(listing, test).Count()));
            },
            100,
            kind);
    }

    /// <summary>
    /// An index of a strategy's listing holds and hashes characters linear in the length of its units' names, however many
    /// places of a name it keys - each a slice of the name, never a copy (<c>TextSlice</c>): one name full of separators,
    /// grown, costs steps that grow evenly - GoogleTest's with a test part grown as well, which each of its suite parts is
    /// keyed with; doctest's of one unit in as many suites as its name has angle brackets, which it is keyed under as many
    /// times as its names and suites together, never their product.
    /// </summary>
    /// <param name="kind">The strategy.</param>
    [Theory]
    [InlineData("doctest")]
    [InlineData("doctest, suites")]
    [InlineData("boost")]
    [InlineData("unittest")]
    [InlineData("catch2")]
    [InlineData("googletest")]
    public void AnIndex_IsLinearInTheLengthOfItsNames(string kind)
    {
        LinearWork.Holds(
            size =>
            {
                var separated = string.Concat(Enumerable.Repeat(kind == "unittest" ? ".mm" : "<ab", size));
                var (strategy, unit, test) = kind switch
                {
                    "doctest" => ((ITestShardStrategy)new DoctestShards(), $"t{separated}", new AffectedTest("test:t", "t", "tests/t.cpp", 1, 1, []) { Name = "t", Cases = true }),
                    "doctest, suites" => (
                        (ITestShardStrategy)new DoctestShards(),
                        $"t{separated}",
                        new AffectedTest("test:t", "t", "tests/t.cpp", 1, 1, []) { Groups = [Suite(size - 1)], Name = "t", Cases = true }),
                    "boost" => ((ITestShardStrategy)new BoostTestShards(), $"case{separated}", new AffectedTest("test:case", "case", "tests/t.cpp", 1, 1, []) { Name = "case", Cases = true }),
                    "catch2" => ((ITestShardStrategy)new Catch2Shards(), $"t{string.Concat(Enumerable.Repeat(" - a", size))}", new AffectedTest("test:t", "t", "tests/t.cpp", 1, 1, []) { Name = "t", Cases = true }),
                    "googletest" => (
                        (ITestShardStrategy)new GoogleTestShards(),
                        $"{string.Concat(Enumerable.Repeat("s/", size))}S.{new string('t', size)}",
                        new AffectedTest("test:t", "t", "tests/t.cpp", 1, 1, []) { Groups = ["S"], Name = new string('t', size), Cases = true }),
                    _ => ((ITestShardStrategy)new UnittestShards(), $"m{separated}.Cases.test_x", new AffectedTest("test:x", "test_x", "mm.py", 1, 1, []) { Name = "test_x", Types = ["Cases"] }),
                };
                IReadOnlyList<string> about = kind == "doctest, suites" ? [$"suite={string.Join('\n', Enumerable.Range(0, size).Select(Suite))}"] : [];
                var listing = new TestListing([new TestUnit(unit, [])], about) { StartsIn = string.Empty };

                return () => Assert.Single(strategy.Holding(listing, test));
            },
            50,
            kind);
    }

    /// <summary>
    /// An index keyed by what a strategy reads of each unit counts a step for each unit indexed and each found, as every index
    /// of a listing does - beside the listing's own order, a step a unit - so a strategy's work through it is seen.
    /// </summary>
    [Fact]
    public void AKeyedIndex_CountsAStepForEachUnitIndexedAndEachFound()
    {
        var listing = new TestListing([new TestUnit("ab", []), new TestUnit("ac", []), new TestUnit("bc", [])]);
        IReadOnlyList<string> found = [];

        var steps = DssHarness.Core.Work.Counted(() => found = [.. ListingIndex.Keyed(listing, "first", unit => [unit.Name[..1]], "a").Select(unit => unit.Name)]);

        Assert.Equal((8L, "ab ac"), (steps, string.Join(' ', found)));
    }

    /// <summary>
    /// A strategy, a listing of <paramref name="size"/> units and as many tests of the graph's, each held by one unit of it.
    /// </summary>
    /// <param name="kind">The strategy, and how its tests are named.</param>
    /// <param name="size">How many.</param>
    private static (ITestShardStrategy Strategy, TestListing Listing, IReadOnlyList<AffectedTest> Tests) Many(string kind, int size)
    {
        var at = Enumerable.Range(0, size).Select(one => one.ToString("D5", System.Globalization.CultureInfo.InvariantCulture)).ToList();
        AffectedTest Of(string path, string name, IReadOnlyList<string?>? groups = null, IReadOnlyList<string>? types = null)
            => new($"test:{name}", name, path, 1, 1, []) { Name = name, Groups = groups, Types = types ?? [] };

        return kind switch
        {
            "doctest" => (
                new DoctestShards(),
                new TestListing([.. at.Select(one => new TestUnit($"case {one}", []))], [.. at.Select(_ => "suite=shop")]),
                [.. at.Select(one => Of("tests/cases.cpp", $"case {one}", ["shop"]))]),
            "doctest, programs of one name" => (
                new DoctestShards(),
                new TestListing([.. at.Select(_ => new TestUnit("case", []))], [.. at.Select(one => $"suite=shop{one}")]),
                [.. at.Select(one => Of("tests/cases.cpp", "case", [$"shop{one}"]))]),
            "boost" => (
                new BoostTestShards(),
                new TestListing([.. at.Select(one => new TestUnit($"shop/case{one}", []))]),
                [.. at.Select(one => Of("tests/cases.cpp", $"case{one}", ["shop"]))]),
            "boost, any suite" => (
                new BoostTestShards(),
                new TestListing([.. at.Select(one => new TestUnit($"shop/case{one}", []))]),
                [.. at.Select(one => Of("tests/cases.cpp", $"case{one}", [null]))]),
            "jasmine" => (
                new JasmineShards(),
                new TestListing([.. at.Select(one => new TestUnit($"shop case {one}", []))]),
                [.. at.Select(one => Of("spec/cases.spec.js", $"case {one}", ["shop"]))]),
            "unittest" => (
                new UnittestShards(),
                new TestListing([.. at.Select(one => new TestUnit($"tests.test_cases.Cases.test_{one}", []))]) { StartsIn = string.Empty },
                [.. at.Select(one => Of("tests/test_cases.py", $"test_{one}", types: ["Cases"]))]),
            "unittest, modules of one class" => (
                new UnittestShards(),
                new TestListing([.. at.Select(one => new TestUnit($"app{one}.tests.ModelTests.test_str", []))]) { StartsIn = string.Empty },
                [.. at.Select(one => Of($"app{one}/tests.py", "test_str", types: ["ModelTests"]))]),
            "mocha" => (
                new MochaShards(),
                new TestListing([.. at.Select(one => new TestUnit($"shop case {one}", []) { Source = "test/cases.test.js" })]) { StartsIn = string.Empty },
                [.. at.Select(one => Of("test/cases.test.js", $"case {one}", ["shop"]))]),
            "pytest" => (
                new PytestShards(),
                new TestListing([.. at.Select(one => new TestUnit($"tests/test_cases.py::test_{one}", []) { Source = "tests/test_cases.py" })]) { StartsIn = string.Empty },
                [.. at.Select(one => Of("tests/test_cases.py", $"test_{one}"))]),
            _ => throw new ArgumentException($"No strategy of the kind '{kind}'.", nameof(kind)),
        };
    }

    /// <summary>The suite of <paramref name="at"/>, every one of one length.</summary>
    private static string Suite(int at) => $"s{at.ToString("D5", System.Globalization.CultureInfo.InvariantCulture)}";

    /// <summary>A test in the file at <paramref name="path"/>, of <paramref name="frameworks"/>, no type running it.</summary>
    private static AffectedTest Test(string path, IReadOnlyList<string> frameworks)
        => new("test", "test", path, 1, 1, frameworks) { Name = "test" };

    /// <summary>The names of the units <paramref name="strategy"/> says hold <paramref name="test"/>, in order.</summary>
    private static IReadOnlyList<string> Held(ITestShardStrategy strategy, TestListing listing, AffectedTest test)
        => [.. strategy.Holding(listing, test).Select(unit => unit.Name).Order(StringComparer.Ordinal)];
}
