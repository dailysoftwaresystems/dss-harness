using DssHarness.Core.Results;
using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Affected;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// What a step that runs the run's work items together gives each runner of the units kept on its leg: each unit found by
/// its name in what the runner lists, and given as a shard of it is given (<see cref="ITestShardStrategy.Give"/>) - the
/// runner's own exact form of naming a unit - never the unit's name after the leg's filter option, which each of these
/// runners reads as a pattern, a test's title, or a list its separator splits.
/// </summary>
public sealed class AffectedKeptRunnersTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A unit the run's work items kept is found by its name in its runner's listing, the unit beside it left out, and given
    /// as the runner names a unit exactly: a file by its path, a title by an anchored escaped expression, a name escaped as
    /// its filter reads it or in a file of names - never as the leg's filter option followed by the unit's name.
    /// </summary>
    [Theory]
    [InlineData("jest")]
    [InlineData("vitest")]
    [InlineData("playwright")]
    [InlineData("mocha")]
    [InlineData("jasmine")]
    [InlineData("ctest")]
    [InlineData("doctest")]
    [InlineData("dart")]
    [InlineData("pytest")]
    public void AUnitKept_IsGivenAsItsRunnerNamesAUnitExactly_NeverAsItsFilter(string runner)
    {
        var row = RowOf(runner);
        var words = row.Command.Split('|');
        var tests = Shards.Tests(
            _temp.Path,
            words[0],
            results => [.. words[1..].Select(word => word.Replace("{results}", results, StringComparison.Ordinal))],
            new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")),
            row.FilterArg);
        var listing = new TestListing([row.Other, row.Unit], row.About);

        var leg = AffectedTests.Kept("native", new AffectedTogether([row.Unit.Name], [], null), row.Strategy, listing);
        var dealt = AffectedTests.Dealt(leg, listing);
        var run = Assert.Single(row.Strategy.Give(tests, listing, dealt, Shards.Next(tests)));

        Assert.Equal([row.Unit.Name], dealt.Select(unit => unit.Name));
        
        // How many tests they hold is said only of a runner whose listing names every unit's.
        var holding = row.Unit.Tests.Count == 0 || row.Other.Tests.Count == 0 ? string.Empty : $", running {row.Unit.Tests.Count} of its {row.Unit.Tests.Count + row.Other.Tests.Count} test(s)";

        Assert.Equal($"the run's work items kept 1 of its 2 unit(s){holding}", leg.Describe());
        Assert.Equal(
            row.Line
                .Replace("{report}", run.Report, StringComparison.Ordinal)
                .Replace("{given}", run.Given, StringComparison.Ordinal)
                .Replace("{output}", Path.Combine(run.Results, "output"), StringComparison.Ordinal)
                .Replace("{results}", run.Results, StringComparison.Ordinal),
            string.Join(' ', [run.Command.Program, .. run.Command.Arguments]));

        if (row.GivenFile is { } file)
        {
            Assert.Equal(file, File.ReadAllText(run.Given));
        }

        var arguments = run.Command.Arguments;

        Assert.DoesNotContain($"{row.FilterArg}={row.Unit.Name}", arguments);
        Assert.DoesNotContain(arguments.Index(), at => at.Item == row.FilterArg && at.Index + 1 < arguments.Count && arguments[at.Index + 1] == row.Unit.Name);
    }

    /// <summary>
    /// A unit its runner listed under a filter as a person wrote it is chosen as listed so, beside what the run's work items
    /// kept; the names a test step's own expression read are found in the listing as the gate finds names, said as its
    /// step's, and one the listing does not hold runs nowhere. A line that says it ran the names its step gave and also what
    /// the run's work items kept, a run again or the tests a call named cannot be, and is said so.
    /// </summary>
    [Fact]
    public void AUnitListedUnderAPersonsFilter_IsChosen_AndTheNamesAStepGaveAreSaidAsItsOwn()
    {
        var cart = Filed("src/cart.test.js", "/app/src/cart.test.js");
        var order = Filed("src/order.test.js", "/app/src/order.test.js");
        var listing = new TestListing([cart, order]);

        var filtered = AffectedTests.Kept("native", new AffectedTogether([], [], null) { Filters = ["cart"] }, new JestShards(), listing, filtered: ["src/cart.test.js"]);

        Assert.Equal([("src/cart.test.js", AffectedSources.Filter)], filtered.Units.Select(unit => (unit.Name, unit.Source)));
        Assert.Equal(["cart"], filtered.Filters);
        Assert.Null(filtered.Problem());
        Assert.Equal("the run's work items kept 1 of its 2 unit(s), 1 of them listed under a filter as a person wrote it", filtered.Describe());

        var given = AffectedTests.Kept("native", AffectedTogether.Given(["src/order.test.js", "Missing.1"], []), new JestShards(), listing);

        Assert.Equal((true, false), (given.Given, given.ByItems));
        Assert.Equal(["src/order.test.js"], given.Units.Select(unit => unit.Name));
        Assert.Null(given.Problem());
        Assert.Equal(
            "the names its step gave chose 1 of its 2 unit(s); it lists no unit and no test named 'Missing.1', named for it, and a name is taken only as its listing names it",
            given.Describe());

        const string Cannot = "leg 'native' says it ran the names its step gave, and that it ran again, ran what the run's work items kept, or ran the tests a call named";

        Assert.Equal([Cannot, Cannot, Cannot], [(given with { ByItems = true }).Problem(), (given with { Again = true }).Problem(), (given with { Asked = true }).Problem()]);
    }

    /// <summary>
    /// What a runner listed under a filter as a person wrote it joins its listing without the filter: each unit it lists
    /// only under the filter added in its order, with what is said of it, and the listing as it was where it adds none;
    /// two listings that say of their units in different ways are refused, for no one listing holds both.
    /// </summary>
    [Fact]
    public void AListingUnderAPersonsFilter_JoinsTheLegsListing_ItsUnitsListedOnlySoAdded()
    {
        var cart = Titled("Cart.Adds", "Cart.Adds");
        var hidden = Titled("Hidden.Adds", "Hidden.Adds");
        var listing = new TestListing([cart], ["cart"]) { AboutEachUnit = true };

        var joined = listing.Joined(new TestListing([hidden, cart], ["hidden", "cart"]) { AboutEachUnit = true });

        Assert.Equal(["Cart.Adds", "Hidden.Adds"], joined.Units.Select(unit => unit.Name));
        Assert.Equal(["cart", "hidden"], joined.About);
        Assert.Same(listing, listing.Joined(new TestListing([cart], ["other"]) { AboutEachUnit = true }));

        var refused = Assert.Throws<HarnessException>(() => listing.Joined(new TestListing([hidden], "of the whole listing")));

        Assert.Equal(
            "what its runner listed under the filter as written says of its units otherwise than what it listed without it, so no one listing holds both",
            refused.Message);
    }

    /// <summary>A unit of a listing, given as <paramref name="given"/>, of one test given so.</summary>
    private static TestUnit Titled(string name, string given) => new(name, [new ListedTest(name, given)]) { Given = given };

    /// <summary>A file of a listing, named from where its tests start and given by its path.</summary>
    private static TestUnit Filed(string name, string given) => new(name, []) { Source = name, Given = given };

    private static Row RowOf(string runner) => runner switch
    {
        "jest" => new(
            new JestShards(),
            "npx|jest|--ci",
            "-t",
            Filed("src/cart.test.js", "/app/src/cart.test.js"),
            Filed("src/order.test.js", "/app/src/order.test.js"),
            [],
            "npx jest --ci --outputFile={report} --json --runTestsByPath /app/src/cart.test.js"),
        "vitest" => new(
            new VitestShards(),
            "npx|vitest|src",
            "-t",
            Filed("src/cart.test.ts", "/app/src/cart.test.ts"),
            Filed("src/order.test.ts", "/app/src/order.test.ts"),
            [],
            "npx vitest run --outputFile.json={report} --reporter=default --reporter=json /app/src/cart.test.ts"),
        "playwright" => new(
            new PlaywrightShards(),
            "npx|playwright|test",
            "-g",
            new TestUnit("[chromium] › cart.spec.ts", []) { Given = "[chromium] › cart.spec.ts" },
            new TestUnit("[chromium] › order.spec.ts", []) { Given = "[chromium] › order.spec.ts" },
            [],
            "npx playwright test --test-list={given} --output={output} --reporter=list,json") { GivenFile = "[chromium] › cart.spec.ts\n" },
        "mocha" => new(
            new MochaShards(),
            "mocha|--recursive",
            "--grep",
            Titled("cart adds", "cart adds"),
            Titled("order adds", "order adds"),
            [],
            @"mocha --recursive --grep=^(?:cart\ adds)$ --no-posix-exit-codes --reporter json --reporter-option output={report}"),
        "jasmine" => new(
            new JasmineShards(),
            "jasmine|--no-color",
            "--filter",
            Titled("cart adds", "cart adds"),
            Titled("order adds", "order adds"),
            [],
            @"jasmine --no-color --filter=^(?:cart\ adds)$ --reporter={results}.reporter.cjs"),
        "ctest" => new(
            new CtestShards(),
            "ctest|--test-dir|b",
            Ctest.FilterArg,
            Titled("Cart.Adds (x)", "Cart.Adds (x)"),
            Titled("Order.Adds", "Order.Adds"),
            ["4.3.2"],
            "ctest --test-dir b --tests-from-file {given} --output-junit {report} --no-tests=ignore") { GivenFile = "Cart.Adds (x)\n" },
        "doctest" => new(
            new DoctestShards(),
            "units|--no-colors",
            "--test-case",
            Titled("with a, comma", @"with a\, comma"),
            Titled("adds", "adds"),
            [],
            @"units --no-colors --test-case=with a\, comma --duration=true --reporters=xml --out={report}"),
        "dart" => new(
            new DartShards(),
            "dart|test",
            "--name",
            Filed("test/cart_test.dart", "test/cart_test.dart"),
            Filed("test/order_test.dart", "test/order_test.dart"),
            [],
            "dart test --file-reporter=json:{report} test/cart_test.dart"),
        "pytest" => new(
            new PytestShards(),
            "pytest|tests",
            "-k",
            Titled("tests/test_cart.py::test_adds[a-1]", "tests/test_cart.py::test_adds[a-1]"),
            Titled("tests/test_order.py::test_adds", "tests/test_order.py::test_adds"),
            [],
            "pytest --junitxml={report} --basetemp={results}.basetemp -- tests/test_cart.py::test_adds[a-1]"),
        _ => throw new ArgumentOutOfRangeException(nameof(runner), runner, "no row of that runner"),
    };

    /// <summary>One runner's row: its strategy, its command's words, its filter option, the unit kept and one beside it, what its listing says, and the command a shard of the unit kept is given.</summary>
    private sealed record Row(ITestShardStrategy Strategy, string Command, string FilterArg, TestUnit Unit, TestUnit Other, IReadOnlyList<string> About, string Line)
    {
        /// <summary>What the file of names it is given holds, where it is given one.</summary>
        public string? GivenFile { get; init; }
    }
}
