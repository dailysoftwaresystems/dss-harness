using DssHarness.Core.Testing;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>
/// Where each runner that is given its shard's names on its command line is given them: where it reads each as that name,
/// never as an option or as a file of arguments whose words it would read in its place (<see cref="RunnerOptions.Place"/>).
/// </summary>
public sealed class RunnerTargetPlacesTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>
    /// A name that begins with <c>-</c> or <c>@</c> reaches its runner as itself: pytest's after a lone <c>--</c> and from
    /// <c>./</c>, for it reads a file of arguments and its plugins look for an option after one too; unittest's after a lone
    /// <c>--</c>, which its parser honours; a path from <c>./</c> where the runner reads it among its options, or as the value
    /// of an option its parser takes for another option where the value begins with <c>-</c> (Cypress's <c>--spec</c>).
    /// </summary>
    [Theory]
    [InlineData("pytest", "-tests/test_cart.py::test_adds", "pytest --junitxml={report} --basetemp={results}.basetemp -- ./-tests/test_cart.py::test_adds")]
    [InlineData("pytest", "@tests/test_cart.py::test_adds", "pytest --junitxml={report} --basetemp={results}.basetemp -- ./@tests/test_cart.py::test_adds")]
    [InlineData("unittest", "-tests.test_cart.Cart.test_adds", "python -c {program} -v -- -tests.test_cart.Cart.test_adds")]
    [InlineData("unittest", "discover", "python -c {program} -v -- discover")]
    [InlineData("jest", "-src/cart.test.js", "npx jest --outputFile={report} --json --runTestsByPath ./-src/cart.test.js")]
    [InlineData("jest", "@src/cart.test.js", "npx jest --outputFile={report} --json --runTestsByPath ./@src/cart.test.js")]
    [InlineData("vitest", "-src/cart.test.ts", "npx vitest run --outputFile.json={report} --reporter=default --reporter=json ./-src/cart.test.ts")]
    [InlineData("vitest", "@src/cart.test.ts", "npx vitest run --outputFile.json={report} --reporter=default --reporter=json ./@src/cart.test.ts")]
    [InlineData("node", "-test/cart.test.mjs", "node --test --test-reporter=tap --test-reporter-destination=stdout --test-reporter={reporter} --test-reporter-destination={report} ./-test/cart.test.mjs")]
    [InlineData("node", "@test/cart.test.mjs", "node --test --test-reporter=tap --test-reporter-destination=stdout --test-reporter={reporter} --test-reporter-destination={report} ./@test/cart.test.mjs")]
    [InlineData("dart", "-test/cart_test.dart", "dart test --file-reporter=json:{report} ./-test/cart_test.dart")]
    [InlineData("dart", "@test/cart_test.dart", "dart test --file-reporter=json:{report} ./@test/cart_test.dart")]
    [InlineData("flutter", "-test/cart_test.dart", "flutter test --file-reporter=json:{report} ./-test/cart_test.dart")]
    [InlineData("flutter", "@test/cart_test.dart", "flutter test --file-reporter=json:{report} ./@test/cart_test.dart")]
    [InlineData("cypress", "-cypress/e2e/cart.cy.js", "cypress run --spec ./-cypress/e2e/cart.cy.js --reporter junit --reporter-options mochaFile={report}")]
    [InlineData("cypress", "@cypress/e2e/cart.cy.js", "cypress run --spec ./@cypress/e2e/cart.cy.js --reporter junit --reporter-options mochaFile={report}")]
    public void A_name_reaches_its_runner_where_it_reads_it_as_itself(string runner, string name, string line)
    {
        var (strategy, command, about) = StrategyOf(runner);
        var words = command.Split('|');
        var tests = Shards.Tests(_temp.Path, words[0], _ => words[1..], new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
        var unit = new TestUnit(name, [new ListedTest(name, name)]) { Source = name, Given = name };
        var run = Assert.Single(strategy.Give(tests, new TestListing([], about), [unit], Shards.Next(tests)));

        Assert.Equal(
            line
                .Replace("{report}", run.Report, StringComparison.Ordinal)
                .Replace("{reporter}", ShardReporters.UrlOf($"{run.Results}.reporter.mjs"), StringComparison.Ordinal)
                .Replace("{program}", ShardReporters.TextOf(ShardReporters.Unittest), StringComparison.Ordinal)
                .Replace("{results}", run.Results, StringComparison.Ordinal),
            string.Join(' ', [run.Command.Program, .. run.Command.Arguments]));
    }

    /// <summary>
    /// A line's room is measured with each name as its runner is given it: two names that take the room exactly as they are
    /// written go in one run where nothing is put before them, and in two where each begins with <c>-</c> and is given from
    /// <c>./</c>, two characters more; unittest's, given after a lone <c>--</c>, are given as they are written and still go in
    /// one. jest's and vitest's room is a shell's, for <c>npx</c> may start them through one; unittest's is what its program
    /// leaves of a line.
    /// </summary>
    [Theory]
    [InlineData("pytest", "-", "tests/test_cart.py::test_adds", "./", 2)]
    [InlineData("pytest", "x", "tests/test_cart.py::test_adds", "", 1)]
    [InlineData("unittest", "-", "tests.test_cart.Cart.test_adds", "", 1)]
    [InlineData("unittest", "x", "tests.test_cart.Cart.test_adds", "", 1)]
    [InlineData("jest", "-", "src/cart.test.js", "./", 2)]
    [InlineData("jest", "x", "src/cart.test.js", "", 1)]
    [InlineData("vitest", "-", "src/cart.test.ts", "./", 2)]
    [InlineData("vitest", "x", "src/cart.test.ts", "", 1)]
    [InlineData("node", "-", "test/cart.test.mjs", "./", 2)]
    [InlineData("node", "x", "test/cart.test.mjs", "", 1)]
    [InlineData("dart", "-", "test/cart_test.dart", "./", 2)]
    [InlineData("dart", "x", "test/cart_test.dart", "", 1)]
    [InlineData("flutter", "-", "test/cart_test.dart", "./", 2)]
    [InlineData("flutter", "x", "test/cart_test.dart", "", 1)]
    public void A_lines_room_is_measured_with_each_name_as_its_runner_is_given_it(string runner, string lead, string end, string before, int runs)
    {
        var (strategy, command, about) = StrategyOf(runner);
        var words = command.Split('|');
        var tests = Shards.Tests(_temp.Path, words[0], _ => words[1..], new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")));
        var room = runner switch
        {
            "jest" or "vitest" => GivenText.LongestForAShell,
            "unittest" => GivenText.Longest - GivenText.LengthOf(ShardReporters.TextOf(ShardReporters.Unittest)),
            _ => GivenText.Longest,
        };
        var written = room - (2 * GivenText.LengthOf(string.Empty));
        string[] names = [Named("a", written / 2), Named("b", written - (written / 2))];
        IReadOnlyList<string> given = [.. names.Select(name => before + name)];
        var made = strategy.Give(
            tests,
            new TestListing([], about),
            [.. names.Select(name => new TestUnit(name, [new ListedTest(name, name)]) { Source = name, Given = name })],
            Shards.Next(tests));
        IReadOnlyList<IReadOnlyList<string>> split = runs == 1 ? [given] : [[given[0]], [given[1]]];

        Assert.Equal(room, names.Sum(GivenText.LengthOf));
        Assert.Equal(split, made.Select(run => (IReadOnlyList<string>)[.. run.Command.Arguments.Where(given.Contains)]));

        string Named(string which, int length) => lead + which + new string('x', length - lead.Length - which.Length - end.Length) + end;
    }

    /// <summary>A runner's strategy, the command that starts it, and what its listing says.</summary>
    private static (ITestShardStrategy Strategy, string Command, string[] About) StrategyOf(string runner) => runner switch
    {
        "pytest" => (new PytestShards(), "pytest|tests", []),
        "unittest" => (new UnittestShards(), "python|-m|unittest", []),
        "jest" => (new JestShards(), "npx|jest", []),
        "vitest" => (new VitestShards(), "npx|vitest|src", []),
        "node" => (new NodeTestShards(), "node|--test", ["tap", "22.12.0"]),
        "dart" => (new DartShards(), "dart|test", []),
        "flutter" => (new FlutterShards(), "flutter|test", []),
        "cypress" => (new CypressShards(), "cypress|run", []),
        _ => throw new ArgumentOutOfRangeException(nameof(runner), runner, "no strategy of that runner"),
    };
}
