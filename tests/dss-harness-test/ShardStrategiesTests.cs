using DssHarness.Core.Results;
using DssHarness.Core.Testing.Shards;

namespace DssHarness.Tests;

/// <summary>Which strategy serves a leg's tests, of every one this build has: told from how they are started, and one alone.</summary>
public sealed class ShardStrategiesTests : IDisposable
{
    private readonly TempDirectory _temp = new();

    /// <inheritdoc/>
    public void Dispose() => _temp.Dispose();

    /// <summary>Each usual way of starting a runner is served by that runner's strategy and by no other; what may start another is served by none.</summary>
    [Theory]
    [InlineData("ctest|--test-dir|build", null, "ctest")]
    [InlineData("dotnet|test|x.sln", "--filter", "dotnet test on VSTest")]
    [InlineData("./tests/unit", "--filter-class", "xUnit v3's own executable")]
    [InlineData("./build/unit", "--gtest_filter=", "GoogleTest")]
    [InlineData("./build/unit|--reporter|junit::out=r.xml", null, "Catch2")]
    [InlineData("node|node_modules/jest/bin/jest.js|--ci", "-t", "jest")]
    [InlineData("npx|jest", "-t", "jest")]
    [InlineData("npm.cmd|test|--|--ci", "-t", "jest")]
    [InlineData("pnpm|exec|vitest|run", "-t", "vitest")]
    [InlineData("yarn|vitest|run", "-t", "vitest")]
    [InlineData("npm|run|unit", "-t", "vitest")]
    [InlineData("npx|playwright|test", "-g", "Playwright")]
    [InlineData("dart|test|--file-reporter|json:r.jsonl", "--name", "dart test")]
    [InlineData("dart|run|test", "--name", "dart test")]
    [InlineData("fvm|dart|test", "--name", "dart test")]
    [InlineData("flutter|test", "--name", "flutter test")]
    [InlineData("fvm|flutter|test", "--name", "flutter test")]
    [InlineData("php|vendor/bin/phpunit", "--filter", "PHPUnit")]
    [InlineData("composer|check", "--filter", "PHPUnit")]
    [InlineData("composer|test", "--filter", null)]
    [InlineData("npm|run|build", null, null)]
    [InlineData("npm|run|unit|--ci", null, null)]
    [InlineData("./build/unit|--reporter|junit", "--test", null)]
    [InlineData("dart|run|build_runner|test", null, null)]
    [InlineData("npx|playwright|show-report", null, null)]
    [InlineData("pytest", "-k", null)]
    public void Each_way_of_starting_a_runner_is_served_by_its_strategy_alone(string command, string? filter, string? runner)
    {
        _temp.WriteFile("package.json", """{ "scripts": { "test": "jest", "unit": "vitest run", "build": "tsc && vitest run" } }""");
        _temp.WriteFile("composer.json", """{ "scripts": { "check": "phpunit --testsuite unit", "test": ["@check", "phpstan"] } }""");

        var tests = Tests(command, filter);

        Assert.Equal(runner is null ? [] : [runner], TestShardStrategies.All.Where(strategy => strategy.Matches(tests)).Select(strategy => strategy.Runner));
    }

    /// <summary>A program given options that each say it is another framework's is refused with both named: nothing says which lists its tests.</summary>
    [Fact]
    public void Tests_two_strategies_would_serve_are_refused()
    {
        var refused = Assert.Throws<HarnessException>(() => ShardedTests.StrategyFor(TestShardStrategies.All, "debug", Tests("./unit|--gtest_shuffle|--rng-seed=1", null)));

        Assert.Equal(
            (HarnessExit.UsageError,
                "Leg 'debug' runs its tests with './unit', and what it is given says that it is each of Catch2, GoogleTest, so nothing was run: run its tests without --shards."),
            (refused.ExitCode, refused.Message));
    }

    private SplitTests Tests(string command, string? filter)
    {
        var words = command.Split('|');

        return Shards.Tests(_temp.Path, words[0], _ => words[1..], new Answers((_, _) => throw new InvalidOperationException("Nothing is asked.")), filter);
    }
}
